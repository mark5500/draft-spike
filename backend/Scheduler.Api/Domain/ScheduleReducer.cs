namespace Scheduler.Api.Domain;

/// <summary>Result of applying one command: the new schedule, which entity ids it touched, and a one-line summary.</summary>
public sealed record Applied(Schedule Schedule, IReadOnlyList<string> Touched, string Summary);

/// <summary>The command could not be applied at all (e.g. it references something that does not exist).</summary>
public sealed class CommandRejectedException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}

/// <summary>
/// Pure function from (schedule, command) to a new schedule. It only rejects commands that
/// cannot be applied; business rules are checked afterwards by ScheduleValidator and never block a save.
/// </summary>
public static class ScheduleReducer
{
    public const string EventEntityId = "event";

    public static Applied Apply(Schedule s, DraftCommand command)
    {
        switch (command)
        {
            case UpdateEvent c:
                return new(
                    s with { Name = c.Name ?? s.Name, DayStart = c.DayStart ?? s.DayStart, DayEnd = c.DayEnd ?? s.DayEnd },
                    [EventEntityId], "Updated event details");

            case AddRoom c:
            {
                var room = new Room(Ids.New("room"), c.Name, c.Capacity);
                return new(s with { Rooms = [.. s.Rooms, room] }, [room.Id], $"Added room {Label(room.Name)}");
            }
            case UpdateRoom c:
            {
                var rooms = Update(s.Rooms, c.RoomId, "roomId",
                    r => r with { Name = c.Name ?? r.Name, Capacity = c.Capacity ?? r.Capacity });
                return new(s with { Rooms = rooms }, [c.RoomId], $"Updated room {Label(Find(rooms, c.RoomId).Name)}");
            }
            case RemoveRoom c:
            {
                var room = Require(s.Rooms, c.RoomId, "roomId");
                var affected = s.Sessions.Where(x => x.RoomId == c.RoomId).Select(x => x.Id).ToList();
                return new(
                    s with
                    {
                        Rooms = s.Rooms.Where(r => r.Id != c.RoomId).ToList(),
                        Sessions = s.Sessions.Select(x => x.RoomId == c.RoomId ? x with { RoomId = null } : x).ToList(),
                    },
                    [c.RoomId, .. affected], $"Removed room {Label(room.Name)}");
            }

            case AddTrack c:
            {
                var track = new Track(Ids.New("trk"), c.Name, c.Color);
                return new(s with { Tracks = [.. s.Tracks, track] }, [track.Id], $"Added track {Label(track.Name)}");
            }
            case UpdateTrack c:
            {
                var tracks = Update(s.Tracks, c.TrackId, "trackId",
                    t => t with { Name = c.Name ?? t.Name, Color = c.Color ?? t.Color });
                return new(s with { Tracks = tracks }, [c.TrackId], $"Updated track {Label(Find(tracks, c.TrackId).Name)}");
            }
            case RemoveTrack c:
            {
                var track = Require(s.Tracks, c.TrackId, "trackId");
                var affected = s.Sessions.Where(x => x.TrackId == c.TrackId).Select(x => x.Id).ToList();
                return new(
                    s with
                    {
                        Tracks = s.Tracks.Where(t => t.Id != c.TrackId).ToList(),
                        Sessions = s.Sessions.Select(x => x.TrackId == c.TrackId ? x with { TrackId = null } : x).ToList(),
                    },
                    [c.TrackId, .. affected], $"Removed track {Label(track.Name)}");
            }

            case AddSpeaker c:
            {
                var speaker = new Speaker(Ids.New("spk"), c.Name, c.Company);
                return new(s with { Speakers = [.. s.Speakers, speaker] }, [speaker.Id], $"Added speaker {Label(speaker.Name)}");
            }
            case UpdateSpeaker c:
            {
                var speakers = Update(s.Speakers, c.SpeakerId, "speakerId",
                    p => p with { Name = c.Name ?? p.Name, Company = c.Company ?? p.Company });
                return new(s with { Speakers = speakers }, [c.SpeakerId], $"Updated speaker {Label(Find(speakers, c.SpeakerId).Name)}");
            }
            case RemoveSpeaker c:
            {
                var speaker = Require(s.Speakers, c.SpeakerId, "speakerId");
                var affected = s.Sessions.Where(x => x.SpeakerIds.Contains(c.SpeakerId)).Select(x => x.Id).ToList();
                return new(
                    s with
                    {
                        Speakers = s.Speakers.Where(p => p.Id != c.SpeakerId).ToList(),
                        Sessions = s.Sessions
                            .Select(x => x.SpeakerIds.Contains(c.SpeakerId)
                                ? x with { SpeakerIds = x.SpeakerIds.Where(id => id != c.SpeakerId).ToList() }
                                : x)
                            .ToList(),
                    },
                    [c.SpeakerId, .. affected], $"Removed speaker {Label(speaker.Name)}");
            }

            case AddSession c:
            {
                if (c.TrackId is not null) Require(s.Tracks, c.TrackId, "trackId");
                if (c.RoomId is not null) Require(s.Rooms, c.RoomId, "roomId");
                var speakerIds = (c.SpeakerIds ?? []).Distinct().ToList();
                foreach (var id in speakerIds) Require(s.Speakers, id, "speakerIds");
                var session = new Session(Ids.New("ses"), c.Title, c.Kind, c.TrackId, c.RoomId, c.Start,
                    c.DurationMinutes, c.ExpectedAttendance, speakerIds);
                return new(s with { Sessions = [.. s.Sessions, session] }, [session.Id], $"Added session {Label(session.Title)}");
            }
            case UpdateSession c:
            {
                var sessions = Update(s.Sessions, c.SessionId, "sessionId", x => x with
                {
                    Title = c.Title ?? x.Title,
                    Kind = c.Kind ?? x.Kind,
                    DurationMinutes = c.DurationMinutes ?? x.DurationMinutes,
                    ExpectedAttendance = c.ExpectedAttendance ?? x.ExpectedAttendance,
                });
                return new(s with { Sessions = sessions }, [c.SessionId], $"Updated session {Label(Find(sessions, c.SessionId).Title)}");
            }
            case ScheduleSession c:
            {
                if (c.RoomId is not null) Require(s.Rooms, c.RoomId, "roomId");
                var sessions = Update(s.Sessions, c.SessionId, "sessionId", x => x with { RoomId = c.RoomId, Start = c.Start });
                var title = Label(Find(sessions, c.SessionId).Title);
                var where = c.RoomId is null ? "no room" : Find(s.Rooms, c.RoomId).Name;
                return new(s with { Sessions = sessions }, [c.SessionId],
                    c.RoomId is null && c.Start is null ? $"Unscheduled session {title}" : $"Scheduled session {title} ({c.Start ?? "no time"}, {where})");
            }
            case SetSessionTrack c:
            {
                if (c.TrackId is not null) Require(s.Tracks, c.TrackId, "trackId");
                var sessions = Update(s.Sessions, c.SessionId, "sessionId", x => x with { TrackId = c.TrackId });
                return new(s with { Sessions = sessions }, [c.SessionId], $"Changed track of session {Label(Find(sessions, c.SessionId).Title)}");
            }
            case SetSessionSpeakers c:
            {
                var speakerIds = c.SpeakerIds.Distinct().ToList();
                foreach (var id in speakerIds) Require(s.Speakers, id, "speakerIds");
                var sessions = Update(s.Sessions, c.SessionId, "sessionId", x => x with { SpeakerIds = speakerIds });
                return new(s with { Sessions = sessions }, [c.SessionId], $"Changed speakers of session {Label(Find(sessions, c.SessionId).Title)}");
            }
            case RemoveSession c:
            {
                var session = Require(s.Sessions, c.SessionId, "sessionId");
                return new(s with { Sessions = s.Sessions.Where(x => x.Id != c.SessionId).ToList() }, [c.SessionId],
                    $"Removed session {Label(session.Title)}");
            }

            default:
                throw new CommandRejectedException("type", $"Unknown command '{command.GetType().Name}'.");
        }
    }

    private static string Label(string name) => string.IsNullOrWhiteSpace(name) ? "(unnamed)" : $"“{name}”";

    private static T Find<T>(IReadOnlyList<T> list, string id) where T : IEntity => list.First(x => x.Id == id);

    private static T Require<T>(IReadOnlyList<T> list, string id, string field) where T : IEntity =>
        list.FirstOrDefault(x => x.Id == id)
        ?? throw new CommandRejectedException(field, $"No {typeof(T).Name.ToLowerInvariant()} with id '{id}' in this draft.");

    private static IReadOnlyList<T> Update<T>(IReadOnlyList<T> list, string id, string field, Func<T, T> change) where T : IEntity
    {
        Require(list, id, field);
        return list.Select(x => x.Id == id ? change(x) : x).ToList();
    }
}
