using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Scheduler.Api.Domain;
using Scheduler.Api.Drafts;

namespace Scheduler.Api.Api;

public sealed record CreateDraftRequest(string? Name);

public sealed record ExecuteCommandsRequest(IReadOnlyList<DraftCommand> Commands);

public sealed record PublishResult(string ConferenceId, int Version);

public static class Endpoints
{
    public static void MapSchedulerApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/conferences", async (DraftService service) => TypedResults.Ok(await service.ListConferencesAsync()))
            .WithName("ListConferences");

        api.MapGet("/drafts", async (DraftService service) => TypedResults.Ok(await service.ListDraftsAsync()))
            .WithName("ListDrafts");

        api.MapPost("/drafts", async (CreateDraftRequest request, DraftService service) =>
                TypedResults.Ok(await service.CreateBlankAsync(request.Name, ChangeOrigin.User)))
            .WithName("CreateDraft");

        api.MapPost("/conferences/{conferenceId}/draft",
                async Task<Results<Ok<Draft>, NotFound>> (string conferenceId, DraftService service) =>
                {
                    try
                    {
                        return TypedResults.Ok(await service.OpenForConferenceAsync(conferenceId, ChangeOrigin.User));
                    }
                    catch (ConferenceNotFoundException)
                    {
                        return TypedResults.NotFound();
                    }
                })
            .WithName("OpenConferenceDraft");

        api.MapGet("/drafts/{draftId}", async Task<Results<Ok<Draft>, NotFound>> (string draftId, DraftService service) =>
            {
                try
                {
                    return TypedResults.Ok(await service.GetAsync(draftId));
                }
                catch (DraftNotFoundException)
                {
                    return TypedResults.NotFound();
                }
            })
            .WithName("GetDraft");

        api.MapPost("/drafts/{draftId}/commands",
                async Task<Results<Ok<Draft>, NotFound, ValidationProblem>> (
                    string draftId,
                    ExecuteCommandsRequest request,
                    [FromHeader(Name = "X-Client-Id")] string? clientId,
                    DraftService service) =>
                {
                    try
                    {
                        return TypedResults.Ok(await service.ExecuteAsync(draftId, request.Commands, ChangeOrigin.User, clientId));
                    }
                    catch (DraftNotFoundException)
                    {
                        return TypedResults.NotFound();
                    }
                    catch (CommandsRejectedException rejected)
                    {
                        return TypedResults.ValidationProblem(rejected.Errors);
                    }
                })
            .WithName("ExecuteCommands");

        api.MapPost("/drafts/{draftId}/publish",
                async Task<Results<Ok<PublishResult>, NotFound, ProblemHttpResult>> (string draftId, DraftService service) =>
                {
                    try
                    {
                        var conference = await service.PublishAsync(draftId);
                        return TypedResults.Ok(new PublishResult(conference.Id, conference.Version));
                    }
                    catch (DraftNotFoundException)
                    {
                        return TypedResults.NotFound();
                    }
                    catch (DraftNotPublishableException blocked)
                    {
                        return TypedResults.Problem(
                            statusCode: StatusCodes.Status422UnprocessableEntity,
                            title: "The draft cannot be published yet.",
                            detail: blocked.Message,
                            extensions: new Dictionary<string, object?> { ["problems"] = blocked.Draft.Problems });
                    }
                })
            .WithName("PublishDraft");

        api.MapDelete("/drafts/{draftId}", async Task<Results<NoContent, NotFound>> (string draftId, DraftService service) =>
            {
                try
                {
                    await service.DiscardAsync(draftId);
                    return TypedResults.NoContent();
                }
                catch (DraftNotFoundException)
                {
                    return TypedResults.NotFound();
                }
            })
            .WithName("DiscardDraft");

        // Live updates for one draft: a snapshot on connect, then one event per change from any source.
        api.MapGet("/drafts/{draftId}/events", (string draftId, DraftService service, EventHub hub, CancellationToken ct) =>
                TypedResults.ServerSentEvents(DraftEvents(draftId, service, hub, ct)))
            .WithName("DraftEvents")
            .Produces<DraftEvent>(StatusCodes.Status200OK, "text/event-stream");

        api.MapGet("/events", (EventHub hub, CancellationToken ct) => TypedResults.ServerSentEvents(CatalogEvents(hub, ct)))
            .WithName("CatalogEvents")
            .Produces<CatalogEvent>(StatusCodes.Status200OK, "text/event-stream");
    }

    private static async IAsyncEnumerable<SseItem<DraftEvent>> DraftEvents(
        string draftId, DraftService service, EventHub hub, [EnumeratorCancellation] CancellationToken ct)
    {
        // Subscribe before reading the draft so no change can slip between the two.
        using var subscription = hub.Subscribe(EventHub.DraftTopic(draftId));

        Draft? current;
        try
        {
            current = await service.GetAsync(draftId);
        }
        catch (DraftNotFoundException)
        {
            current = null;
        }

        if (current is null)
        {
            yield return new SseItem<DraftEvent>(new DraftEvent("discarded", null, null));
            yield break;
        }

        yield return new SseItem<DraftEvent>(new DraftEvent("snapshot", current, current.ConferenceId));

        await foreach (var message in subscription.Reader.ReadAllAsync(ct))
        {
            if (message is DraftEvent draftEvent) yield return new SseItem<DraftEvent>(draftEvent);
        }
    }

    private static async IAsyncEnumerable<SseItem<CatalogEvent>> CatalogEvents(
        EventHub hub, [EnumeratorCancellation] CancellationToken ct)
    {
        using var subscription = hub.Subscribe(EventHub.CatalogTopic);
        yield return new SseItem<CatalogEvent>(new CatalogEvent("connected"));

        await foreach (var message in subscription.Reader.ReadAllAsync(ct))
        {
            if (message is CatalogEvent catalogEvent) yield return new SseItem<CatalogEvent>(catalogEvent);
        }
    }
}
