using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Scheduler.Api.Domain;
using Scheduler.Api.Drafts;

namespace Scheduler.Api.Mcp;

/// <summary>
/// MCP tools over the user's drafts. Each mutating tool builds a DraftCommand and sends it through
/// DraftService with origin Agent, so the browser sees the change live and attributes it to the agent.
/// Every mutating tool returns the draft's remaining problems so the agent can correct itself.
/// </summary>
[McpServerToolType]
public sealed class ScheduleTools(DraftService service, EventHub hub)
{
    // ---- Reading ----

    [McpServerTool(Name = "list_conferences"), Description("Lists the user's published conferences. draftId is set when the user already has a draft of that conference.")]
    public async Task<string> ListConferences() => Json(await service.ListConferencesAsync());

    [McpServerTool(Name = "list_drafts"), Description("Lists the user's drafts (unpublished, possibly invalid work in progress).")]
    public async Task<string> ListDrafts() => Json(await service.ListDraftsAsync());

    [McpServerTool(Name = "get_active_draft"), Description("Returns the draft the user currently has open in the designer, including its schedule and validation problems. Use this when the user says 'this schedule' or 'what I'm looking at'.")]
    public async Task<string> GetActiveDraft()
    {
        var draftId = hub.ActiveDraftId();
        return draftId is null
            ? Json(new { active = false, message = "No draft is open in the designer right now. Use list_drafts or create_draft." })
            : await GetDraft(draftId);
    }

    [McpServerTool(Name = "get_draft"), Description("Returns a draft's full schedule (rooms, tracks, speakers, sessions with their ids) and its validation problems.")]
    public Task<string> GetDraft([Description("Draft id")] string draftId) =>
        Guarded(async () => Describe(await service.GetAsync(draftId)));

    // ---- Draft lifecycle ----

    [McpServerTool(Name = "create_draft"), Description("Creates a draft. Pass conferenceId to edit a published conference (returns the existing draft if there is one); omit it to start a brand new conference.")]
    public Task<string> CreateDraft(
        [Description("Published conference to edit; omit for a new conference")] string? conferenceId = null,
        [Description("Name for a new conference")] string? name = null) =>
        Guarded(async () => Describe(conferenceId is null
            ? await service.CreateBlankAsync(name, ChangeOrigin.Agent)
            : await service.OpenForConferenceAsync(conferenceId, ChangeOrigin.Agent)));

    [McpServerTool(Name = "publish_draft"), Description("Publishes a draft as the live conference. Fails while the draft has validation problems.")]
    public Task<string> PublishDraft([Description("Draft id")] string draftId) =>
        Guarded(async () =>
        {
            var conference = await service.PublishAsync(draftId);
            return new { published = true, conferenceId = conference.Id, version = conference.Version };
        });

    [McpServerTool(Name = "discard_draft"), Description("Discards a draft and all its unpublished changes. This cannot be undone.")]
    public Task<string> DiscardDraft([Description("Draft id")] string draftId) =>
        Guarded(async () =>
        {
            await service.DiscardAsync(draftId);
            return new { discarded = true, draftId };
        });

    // ---- Event ----

    [McpServerTool(Name = "set_event_options"), Description("Sets the event's name and/or the day's start and end times. Omitted values are left unchanged.")]
    public Task<string> SetEventOptions(
        [Description("Draft id")] string draftId,
        string? name = null,
        [Description("24-hour HH:mm")] string? dayStart = null,
        [Description("24-hour HH:mm")] string? dayEnd = null) =>
        Run(draftId, new UpdateEvent(name, dayStart, dayEnd));

    // ---- Rooms ----

    [McpServerTool(Name = "add_room"), Description("Adds a room.")]
    public Task<string> AddRoom([Description("Draft id")] string draftId, string name, int capacity) =>
        Run(draftId, new AddRoom(name, capacity));

    [McpServerTool(Name = "update_room"), Description("Renames a room and/or changes its capacity. Omitted values are left unchanged.")]
    public Task<string> UpdateRoom([Description("Draft id")] string draftId, string roomId, string? name = null, int? capacity = null) =>
        Run(draftId, new UpdateRoom(roomId, name, capacity));

    [McpServerTool(Name = "delete_room"), Description("Deletes a room. Sessions in it lose their room.")]
    public Task<string> DeleteRoom([Description("Draft id")] string draftId, string roomId) =>
        Run(draftId, new RemoveRoom(roomId));

    // ---- Tracks ----

    [McpServerTool(Name = "add_track"), Description("Adds a track (a themed strand of sessions).")]
    public Task<string> AddTrack(
        [Description("Draft id")] string draftId,
        string name,
        [Description("Hex colour like #3b82f6")] string color = "#6366f1") =>
        Run(draftId, new AddTrack(name, color));

    [McpServerTool(Name = "update_track"), Description("Renames and/or recolours a track. Omitted values are left unchanged.")]
    public Task<string> UpdateTrack([Description("Draft id")] string draftId, string trackId, string? name = null, string? color = null) =>
        Run(draftId, new UpdateTrack(trackId, name, color));

    [McpServerTool(Name = "delete_track"), Description("Deletes a track. Sessions in it lose their track.")]
    public Task<string> DeleteTrack([Description("Draft id")] string draftId, string trackId) =>
        Run(draftId, new RemoveTrack(trackId));

    // ---- Speakers ----

    [McpServerTool(Name = "add_speaker"), Description("Adds a speaker.")]
    public Task<string> AddSpeaker([Description("Draft id")] string draftId, string name, string? company = null) =>
        Run(draftId, new AddSpeaker(name, company));

    [McpServerTool(Name = "update_speaker"), Description("Changes a speaker's name and/or company. Omitted values are left unchanged.")]
    public Task<string> UpdateSpeaker([Description("Draft id")] string draftId, string speakerId, string? name = null, string? company = null) =>
        Run(draftId, new UpdateSpeaker(speakerId, name, company));

    [McpServerTool(Name = "delete_speaker"), Description("Deletes a speaker and removes them from any sessions.")]
    public Task<string> DeleteSpeaker([Description("Draft id")] string draftId, string speakerId) =>
        Run(draftId, new RemoveSpeaker(speakerId));

    // ---- Sessions ----

    [McpServerTool(Name = "add_session"), Description("Adds a session. Room, start, track and speakers are optional and can be set later, but the draft cannot be published until they are.")]
    public Task<string> AddSession(
        [Description("Draft id")] string draftId,
        string title,
        [Description("talk | keynote | workshop | break")] string kind = "talk",
        int durationMinutes = 45,
        int expectedAttendance = 0,
        string? roomId = null,
        [Description("24-hour HH:mm")] string? start = null,
        string? trackId = null,
        string[]? speakerIds = null) =>
        Guarded(async () => Summarize(await service.ExecuteAsync(draftId,
            [new AddSession(title, ParseKind(kind), trackId, roomId, start, durationMinutes, expectedAttendance, speakerIds)],
            ChangeOrigin.Agent, null)));

    [McpServerTool(Name = "update_session"), Description("Changes a session's title, kind, duration or expected attendance. Omitted values are left unchanged.")]
    public Task<string> UpdateSession(
        [Description("Draft id")] string draftId,
        string sessionId,
        string? title = null,
        [Description("talk | keynote | workshop | break")] string? kind = null,
        int? durationMinutes = null,
        int? expectedAttendance = null) =>
        Guarded(async () => Summarize(await service.ExecuteAsync(draftId,
            [new UpdateSession(sessionId, title, kind is null ? null : ParseKind(kind), durationMinutes, expectedAttendance)],
            ChangeOrigin.Agent, null)));

    [McpServerTool(Name = "schedule_session"), Description("Moves a session: sets its room and start time exactly as given. Omit a value to clear it (e.g. omit both to unschedule).")]
    public Task<string> ScheduleSession(
        [Description("Draft id")] string draftId,
        string sessionId,
        string? roomId = null,
        [Description("24-hour HH:mm")] string? start = null) =>
        Run(draftId, new ScheduleSession(sessionId, roomId, start));

    [McpServerTool(Name = "set_session_track"), Description("Puts a session in a track; omit trackId to clear it.")]
    public Task<string> SetSessionTrack([Description("Draft id")] string draftId, string sessionId, string? trackId = null) =>
        Run(draftId, new SetSessionTrack(sessionId, trackId));

    [McpServerTool(Name = "set_session_speakers"), Description("Replaces the speakers of a session with exactly the given list.")]
    public Task<string> SetSessionSpeakers([Description("Draft id")] string draftId, string sessionId, string[] speakerIds) =>
        Run(draftId, new SetSessionSpeakers(sessionId, speakerIds));

    [McpServerTool(Name = "delete_session"), Description("Deletes a session.")]
    public Task<string> DeleteSession([Description("Draft id")] string draftId, string sessionId) =>
        Run(draftId, new RemoveSession(sessionId));

    // ---- Plumbing ----

    private Task<string> Run(string draftId, DraftCommand command) =>
        Guarded(async () => Summarize(await service.ExecuteAsync(draftId, [command], ChangeOrigin.Agent, null)));

    /// <summary>Turns domain failures into MCP tool errors the agent can read.</summary>
    private static async Task<string> Guarded(Func<Task<object>> action)
    {
        try
        {
            return Json(await action());
        }
        catch (CommandsRejectedException rejected)
        {
            throw new McpException("Rejected: " + string.Join(" ", rejected.Errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}")));
        }
        catch (DraftNotPublishableException blocked)
        {
            throw new McpException($"{blocked.Message} Fix these first: {Json(blocked.Draft.Problems)}");
        }
        catch (Exception e) when (e is DraftNotFoundException or ConferenceNotFoundException or ArgumentException)
        {
            throw new McpException(e.Message);
        }
    }

    private static SessionKind ParseKind(string kind) =>
        Enum.TryParse<SessionKind>(kind, ignoreCase: true, out var parsed)
            ? parsed
            : throw new ArgumentException($"Unknown session kind '{kind}'. Use talk, keynote, workshop or break.");

    /// <summary>What a mutating tool reports back: what changed and what is still wrong.</summary>
    private static object Summarize(Draft draft) => new
    {
        draftId = draft.Id,
        revision = draft.Revision,
        change = draft.LastChange?.Summary,
        changedIds = draft.LastChange?.EntityIds,
        canPublish = draft.Problems.Count == 0,
        problems = draft.Problems,
    };

    private static object Describe(Draft draft) => new
    {
        draftId = draft.Id,
        conferenceId = draft.ConferenceId,
        revision = draft.Revision,
        canPublish = draft.Problems.Count == 0,
        schedule = draft.Schedule,
        problems = draft.Problems,
    };

    // Tool results are read by a model, so keep quotes and other non-ASCII characters readable.
    private static readonly JsonSerializerOptions ToolJson = new(JsonConfig.Options)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string Json(object value) => JsonSerializer.Serialize(value, ToolJson);
}
