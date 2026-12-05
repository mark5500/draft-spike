using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Scheduler.Api.Domain;
using Scheduler.Api.Drafts;

namespace Scheduler.Api.Mcp;

/// <summary>
/// MCP tools over the user's drafts. Each mutating tool builds a SchedulePatch - the same thing the
/// browser sends - and passes it to DraftService with origin Agent, so the browser sees the change
/// live and attributes it to the agent.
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
        Patch(draftId, new SchedulePatch { Event = Given(("name", name), ("dayStart", dayStart), ("dayEnd", dayEnd)) });

    // ---- Rooms ----

    [McpServerTool(Name = "add_room"), Description("Adds a room.")]
    public Task<string> AddRoom([Description("Draft id")] string draftId, string name, int capacity) =>
        Patch(draftId, new SchedulePatch { Rooms = One(Ids.New("room"), Exactly(("name", name), ("capacity", capacity))) });

    [McpServerTool(Name = "update_room"), Description("Renames a room and/or changes its capacity. Omitted values are left unchanged.")]
    public Task<string> UpdateRoom([Description("Draft id")] string draftId, string roomId, string? name = null, int? capacity = null) =>
        Patch(draftId, new SchedulePatch { Rooms = One(roomId, Given(("name", name), ("capacity", capacity))) });

    [McpServerTool(Name = "delete_room"), Description("Deletes a room. Sessions in it lose their room.")]
    public Task<string> DeleteRoom([Description("Draft id")] string draftId, string roomId) =>
        Patch(draftId, new SchedulePatch { Rooms = One(roomId, null) });

    // ---- Tracks ----

    [McpServerTool(Name = "add_track"), Description("Adds a track (a themed strand of sessions).")]
    public Task<string> AddTrack(
        [Description("Draft id")] string draftId,
        string name,
        [Description("Hex colour like #3b82f6")] string color = "#6366f1") =>
        Patch(draftId, new SchedulePatch { Tracks = One(Ids.New("trk"), Exactly(("name", name), ("color", color))) });

    [McpServerTool(Name = "update_track"), Description("Renames and/or recolours a track. Omitted values are left unchanged.")]
    public Task<string> UpdateTrack([Description("Draft id")] string draftId, string trackId, string? name = null, string? color = null) =>
        Patch(draftId, new SchedulePatch { Tracks = One(trackId, Given(("name", name), ("color", color))) });

    [McpServerTool(Name = "delete_track"), Description("Deletes a track. Sessions in it lose their track.")]
    public Task<string> DeleteTrack([Description("Draft id")] string draftId, string trackId) =>
        Patch(draftId, new SchedulePatch { Tracks = One(trackId, null) });

    // ---- Speakers ----

    [McpServerTool(Name = "add_speaker"), Description("Adds a speaker.")]
    public Task<string> AddSpeaker([Description("Draft id")] string draftId, string name, string? company = null) =>
        Patch(draftId, new SchedulePatch { Speakers = One(Ids.New("spk"), Exactly(("name", name), ("company", company))) });

    [McpServerTool(Name = "update_speaker"), Description("Changes a speaker's name and/or company. Omitted values are left unchanged.")]
    public Task<string> UpdateSpeaker([Description("Draft id")] string draftId, string speakerId, string? name = null, string? company = null) =>
        Patch(draftId, new SchedulePatch { Speakers = One(speakerId, Given(("name", name), ("company", company))) });

    [McpServerTool(Name = "delete_speaker"), Description("Deletes a speaker and removes them from any sessions.")]
    public Task<string> DeleteSpeaker([Description("Draft id")] string draftId, string speakerId) =>
        Patch(draftId, new SchedulePatch { Speakers = One(speakerId, null) });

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
        Patch(draftId, new SchedulePatch
        {
            Sessions = One(Ids.New("ses"), Exactly(
                ("title", title), ("kind", kind), ("trackId", trackId), ("roomId", roomId), ("start", start),
                ("durationMinutes", durationMinutes), ("expectedAttendance", expectedAttendance),
                ("speakerIds", List(speakerIds ?? [])))),
        });

    [McpServerTool(Name = "update_session"), Description("Changes a session's title, kind, duration or expected attendance. Omitted values are left unchanged.")]
    public Task<string> UpdateSession(
        [Description("Draft id")] string draftId,
        string sessionId,
        string? title = null,
        [Description("talk | keynote | workshop | break")] string? kind = null,
        int? durationMinutes = null,
        int? expectedAttendance = null) =>
        Patch(draftId, new SchedulePatch
        {
            Sessions = One(sessionId, Given(
                ("title", title), ("kind", kind), ("durationMinutes", durationMinutes), ("expectedAttendance", expectedAttendance))),
        });

    [McpServerTool(Name = "schedule_session"), Description("Moves a session: sets its room and start time exactly as given. Omit a value to clear it (e.g. omit both to unschedule).")]
    public Task<string> ScheduleSession(
        [Description("Draft id")] string draftId,
        string sessionId,
        string? roomId = null,
        [Description("24-hour HH:mm")] string? start = null) =>
        Patch(draftId, new SchedulePatch { Sessions = One(sessionId, Exactly(("roomId", roomId), ("start", start))) });

    [McpServerTool(Name = "set_session_track"), Description("Puts a session in a track; omit trackId to clear it.")]
    public Task<string> SetSessionTrack([Description("Draft id")] string draftId, string sessionId, string? trackId = null) =>
        Patch(draftId, new SchedulePatch { Sessions = One(sessionId, Exactly(("trackId", trackId))) });

    [McpServerTool(Name = "set_session_speakers"), Description("Replaces the speakers of a session with exactly the given list.")]
    public Task<string> SetSessionSpeakers([Description("Draft id")] string draftId, string sessionId, string[] speakerIds) =>
        Patch(draftId, new SchedulePatch { Sessions = One(sessionId, Exactly(("speakerIds", List(speakerIds)))) });

    [McpServerTool(Name = "delete_session"), Description("Deletes a session.")]
    public Task<string> DeleteSession([Description("Draft id")] string draftId, string sessionId) =>
        Patch(draftId, new SchedulePatch { Sessions = One(sessionId, null) });

    // ---- Plumbing ----

    private Task<string> Patch(string draftId, SchedulePatch patch) =>
        Guarded(async () => Summarize(await service.PatchAsync(draftId, patch, ChangeOrigin.Agent, null)));

    private static Dictionary<string, JsonObject?> One(string id, JsonObject? fields) => new() { [id] = fields };

    /// <summary>Fields set exactly as given, nulls included.</summary>
    private static JsonObject Exactly(params (string Name, JsonNode? Value)[] fields) =>
        new(fields.Select(f => KeyValuePair.Create(f.Name, f.Value)));

    /// <summary>Only the fields the agent gave a value for; the rest are left unchanged.</summary>
    private static JsonObject Given(params (string Name, JsonNode? Value)[] fields) =>
        Exactly(fields.Where(f => f.Value is not null).ToArray());

    private static JsonArray List(string[] values) => new(values.Select(v => (JsonNode?)v).ToArray());

    /// <summary>Turns domain failures into MCP tool errors the agent can read.</summary>
    private static async Task<string> Guarded(Func<Task<object>> action)
    {
        try
        {
            return Json(await action());
        }
        catch (PatchRejectedException rejected)
        {
            throw new McpException("Rejected: " + string.Join(" ", rejected.Errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}")));
        }
        catch (DraftNotPublishableException blocked)
        {
            throw new McpException($"{blocked.Message} Fix these first: {Json(blocked.Draft.Problems)}");
        }
        catch (Exception e) when (e is DraftNotFoundException or ConferenceNotFoundException)
        {
            throw new McpException(e.Message);
        }
    }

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
