using System.Text.Json.Serialization;

namespace Scheduler.Api.Domain;

/// <summary>
/// Every change to a draft is one of these. The HTTP API and the MCP tools both
/// produce commands and hand them to DraftService, so there is one mutation path.
/// On "update" commands a null property means "leave unchanged".
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(UpdateEvent), "updateEvent")]
[JsonDerivedType(typeof(AddRoom), "addRoom")]
[JsonDerivedType(typeof(UpdateRoom), "updateRoom")]
[JsonDerivedType(typeof(RemoveRoom), "removeRoom")]
[JsonDerivedType(typeof(AddTrack), "addTrack")]
[JsonDerivedType(typeof(UpdateTrack), "updateTrack")]
[JsonDerivedType(typeof(RemoveTrack), "removeTrack")]
[JsonDerivedType(typeof(AddSpeaker), "addSpeaker")]
[JsonDerivedType(typeof(UpdateSpeaker), "updateSpeaker")]
[JsonDerivedType(typeof(RemoveSpeaker), "removeSpeaker")]
[JsonDerivedType(typeof(AddSession), "addSession")]
[JsonDerivedType(typeof(UpdateSession), "updateSession")]
[JsonDerivedType(typeof(ScheduleSession), "scheduleSession")]
[JsonDerivedType(typeof(SetSessionTrack), "setSessionTrack")]
[JsonDerivedType(typeof(SetSessionSpeakers), "setSessionSpeakers")]
[JsonDerivedType(typeof(RemoveSession), "removeSession")]
public abstract record DraftCommand;

public sealed record UpdateEvent(string? Name, string? DayStart, string? DayEnd) : DraftCommand;

public sealed record AddRoom(string Name, int Capacity) : DraftCommand;
public sealed record UpdateRoom(string RoomId, string? Name, int? Capacity) : DraftCommand;
public sealed record RemoveRoom(string RoomId) : DraftCommand;

public sealed record AddTrack(string Name, string Color) : DraftCommand;
public sealed record UpdateTrack(string TrackId, string? Name, string? Color) : DraftCommand;
public sealed record RemoveTrack(string TrackId) : DraftCommand;

public sealed record AddSpeaker(string Name, string? Company) : DraftCommand;
public sealed record UpdateSpeaker(string SpeakerId, string? Name, string? Company) : DraftCommand;
public sealed record RemoveSpeaker(string SpeakerId) : DraftCommand;

public sealed record AddSession(
    string Title,
    SessionKind Kind,
    string? TrackId,
    string? RoomId,
    string? Start,
    int DurationMinutes,
    int ExpectedAttendance,
    IReadOnlyList<string>? SpeakerIds) : DraftCommand;

public sealed record UpdateSession(
    string SessionId,
    string? Title,
    SessionKind? Kind,
    int? DurationMinutes,
    int? ExpectedAttendance) : DraftCommand;

/// <summary>Sets room and start exactly as given; null unschedules that part.</summary>
public sealed record ScheduleSession(string SessionId, string? RoomId, string? Start) : DraftCommand;

/// <summary>Null TrackId clears the track.</summary>
public sealed record SetSessionTrack(string SessionId, string? TrackId) : DraftCommand;

public sealed record SetSessionSpeakers(string SessionId, IReadOnlyList<string> SpeakerIds) : DraftCommand;

public sealed record RemoveSession(string SessionId) : DraftCommand;
