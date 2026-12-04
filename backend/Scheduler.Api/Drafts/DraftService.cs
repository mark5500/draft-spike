using System.Collections.Concurrent;
using Scheduler.Api.Domain;
using Scheduler.Api.Validation;

namespace Scheduler.Api.Drafts;

public sealed class DraftNotFoundException(string id) : Exception($"No draft with id '{id}'.");

public sealed class ConferenceNotFoundException(string id) : Exception($"No conference with id '{id}'.");

/// <summary>One or more commands in a batch were rejected. Keys look like "commands[0].roomId".</summary>
public sealed class CommandsRejectedException(IDictionary<string, string[]> errors)
    : Exception("One or more commands were rejected.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>Publishing was refused because the draft still has problems.</summary>
public sealed class DraftNotPublishableException(Draft draft)
    : Exception($"The draft has {draft.Problems.Count} unresolved problem(s).")
{
    public Draft Draft { get; } = draft;
}

/// <summary>
/// The single mutation path for drafts. The HTTP endpoints and the MCP tools both call this,
/// so every change is validated, revisioned, persisted and broadcast the same way.
/// </summary>
public sealed class DraftService(
    IDraftRepository drafts,
    IConferenceRepository conferences,
    ICurrentUser user,
    EventHub hub,
    CommandValidator commandValidator,
    ScheduleValidator scheduleValidator)
{
    // Commands on one draft are applied one at a time.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public async Task<IReadOnlyList<ConferenceSummary>> ListConferencesAsync()
    {
        var mine = await drafts.ListByOwnerAsync(user.Id);
        return (await conferences.ListByOwnerAsync(user.Id))
            .Select(c => new ConferenceSummary(c.Id, c.Schedule.Name, c.Version, c.Schedule.Rooms.Count,
                c.Schedule.Sessions.Count, c.PublishedAt, mine.FirstOrDefault(d => d.ConferenceId == c.Id)?.Id))
            .ToList();
    }

    public async Task<IReadOnlyList<DraftSummary>> ListDraftsAsync() =>
        (await drafts.ListByOwnerAsync(user.Id))
        .Select(d => new DraftSummary(d.Id, d.ConferenceId, d.Schedule.Name, d.Revision, d.Problems.Count, d.UpdatedAt))
        .ToList();

    public async Task<Draft> GetAsync(string draftId)
    {
        var draft = await drafts.GetAsync(draftId);
        return draft is not null && draft.OwnerId == user.Id ? draft : throw new DraftNotFoundException(draftId);
    }

    /// <summary>Starts a draft for a brand new conference.</summary>
    public async Task<Draft> CreateBlankAsync(string? name, ChangeOrigin origin)
    {
        var draft = NewDraft(null, Schedule.Blank(name ?? "Untitled conference"), origin, "Started a new conference");
        await drafts.SaveAsync(draft);
        hub.Publish(EventHub.CatalogTopic, new CatalogEvent("draftCreated"));
        return draft;
    }

    /// <summary>Returns the user's draft of a published conference, creating it from the published version if needed.</summary>
    public async Task<Draft> OpenForConferenceAsync(string conferenceId, ChangeOrigin origin)
    {
        var conference = await conferences.GetAsync(conferenceId);
        if (conference is null || conference.OwnerId != user.Id) throw new ConferenceNotFoundException(conferenceId);

        var existing = (await drafts.ListByOwnerAsync(user.Id)).FirstOrDefault(d => d.ConferenceId == conferenceId);
        if (existing is not null) return existing;

        var draft = NewDraft(conferenceId, conference.Schedule, origin, "Started editing");
        await drafts.SaveAsync(draft);
        hub.Publish(EventHub.CatalogTopic, new CatalogEvent("draftCreated"));
        return draft;
    }

    /// <summary>
    /// Applies a batch of commands atomically: either all are applied and the draft moves to a new
    /// revision, or none are and CommandsRejectedException says why.
    /// </summary>
    public async Task<Draft> ExecuteAsync(string draftId, IReadOnlyList<DraftCommand> commands, ChangeOrigin origin, string? clientId)
    {
        var gate = _locks.GetOrAdd(draftId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            var draft = await GetAsync(draftId);
            if (commands.Count == 0) return draft;

            var errors = new Dictionary<string, string[]>();
            var schedule = draft.Schedule;
            var touched = new List<string>();
            var summaries = new List<string>();

            for (var i = 0; i < commands.Count; i++)
            {
                var failures = commandValidator.Validate(commands[i]);
                if (failures.Count > 0)
                {
                    foreach (var group in failures.GroupBy(f => f.PropertyName))
                        errors[$"commands[{i}].{ProblemMapper.Camel(group.Key)}"] = group.Select(f => f.ErrorMessage).ToArray();
                    continue;
                }

                try
                {
                    var applied = ScheduleReducer.Apply(schedule, commands[i]);
                    schedule = applied.Schedule;
                    touched.AddRange(applied.Touched);
                    summaries.Add(applied.Summary);
                }
                catch (CommandRejectedException rejected)
                {
                    errors[$"commands[{i}].{rejected.Field}"] = [rejected.Message];
                }
            }

            if (errors.Count > 0) throw new CommandsRejectedException(errors);

            var now = DateTimeOffset.UtcNow;
            var updated = draft with
            {
                Revision = draft.Revision + 1,
                Schedule = schedule,
                Problems = Validate(schedule),
                LastChange = new ChangeInfo(origin, clientId, string.Join("; ", summaries), touched.Distinct().ToList(), now),
                UpdatedAt = now,
            };
            await drafts.SaveAsync(updated);

            hub.Publish(EventHub.DraftTopic(draftId), new DraftEvent("snapshot", updated, updated.ConferenceId));
            if (draft.Schedule.Name != schedule.Name || draft.Problems.Count != updated.Problems.Count)
                hub.Publish(EventHub.CatalogTopic, new CatalogEvent("draftChanged"));
            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Publishes the draft as the live conference and removes the draft. Refused while problems remain.</summary>
    public async Task<Conference> PublishAsync(string draftId)
    {
        var gate = _locks.GetOrAdd(draftId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync();
        try
        {
            var draft = await GetAsync(draftId);
            if (draft.Problems.Count > 0) throw new DraftNotPublishableException(draft);

            var previous = draft.ConferenceId is null ? null : await conferences.GetAsync(draft.ConferenceId);
            var conference = new Conference(
                draft.ConferenceId ?? Ids.New("conf"), user.Id, (previous?.Version ?? 0) + 1, draft.Schedule, DateTimeOffset.UtcNow);

            await conferences.SaveAsync(conference);
            await drafts.DeleteAsync(draftId);

            hub.Publish(EventHub.DraftTopic(draftId), new DraftEvent("published", null, conference.Id));
            hub.Publish(EventHub.CatalogTopic, new CatalogEvent("published"));
            return conference;
        }
        finally
        {
            gate.Release();
            _locks.TryRemove(draftId, out _);
        }
    }

    public async Task DiscardAsync(string draftId)
    {
        var draft = await GetAsync(draftId);
        await drafts.DeleteAsync(draftId);
        _locks.TryRemove(draftId, out _);

        hub.Publish(EventHub.DraftTopic(draftId), new DraftEvent("discarded", null, draft.ConferenceId));
        hub.Publish(EventHub.CatalogTopic, new CatalogEvent("draftDiscarded"));
    }

    private Draft NewDraft(string? conferenceId, Schedule schedule, ChangeOrigin origin, string summary)
    {
        var now = DateTimeOffset.UtcNow;
        return new Draft(Ids.New("draft"), user.Id, conferenceId, 1, schedule, Validate(schedule),
            new ChangeInfo(origin, null, summary, [], now), now);
    }

    private IReadOnlyList<Problem> Validate(Schedule schedule) =>
        ProblemMapper.ToProblems(schedule, scheduleValidator.Validate(schedule));
}
