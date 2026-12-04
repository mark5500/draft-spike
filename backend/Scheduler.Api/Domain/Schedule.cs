namespace Scheduler.Api.Domain;

public enum SessionKind { Talk, Keynote, Workshop, Break }

public interface IEntity
{
    string Id { get; }
}

public sealed record Room(string Id, string Name, int Capacity) : IEntity;

public sealed record Track(string Id, string Name, string Color) : IEntity;

public sealed record Speaker(string Id, string Name, string? Company) : IEntity;

/// <summary>Start is "HH:mm" on the event day; null RoomId/Start means not scheduled yet.</summary>
public sealed record Session(
    string Id,
    string Title,
    SessionKind Kind,
    string? TrackId,
    string? RoomId,
    string? Start,
    int DurationMinutes,
    int ExpectedAttendance,
    IReadOnlyList<string> SpeakerIds) : IEntity;

/// <summary>The thing being designed: a single-day conference schedule.</summary>
public sealed record Schedule(
    string Name,
    string DayStart,
    string DayEnd,
    IReadOnlyList<Room> Rooms,
    IReadOnlyList<Track> Tracks,
    IReadOnlyList<Speaker> Speakers,
    IReadOnlyList<Session> Sessions)
{
    public static Schedule Blank(string name) => new(name, "09:00", "17:00", [], [], [], []);
}

public static class Ids
{
    public static string New(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..(prefix.Length + 9)];
}

public static class Time
{
    /// <summary>Parses "HH:mm" into minutes since midnight.</summary>
    public static bool TryParse(string? value, out int minutes)
    {
        minutes = 0;
        if (value is null || !TimeOnly.TryParseExact(value, "HH:mm", out var t)) return false;
        minutes = t.Hour * 60 + t.Minute;
        return true;
    }
}
