using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using Scheduler.Api.Domain;
using Scheduler.Api.Drafts;

namespace Scheduler.Api.Validation;

/// <summary>
/// Business rules for a whole schedule. Runs after every command; failures are stored on the
/// draft as problems and only block publishing, never saving.
/// </summary>
public sealed class ScheduleValidator : AbstractValidator<Schedule>
{
    public ScheduleValidator()
    {
        RuleFor(s => s.Name).NotEmpty().WithErrorCode("required").WithMessage("Give the event a name.");
        RuleFor(s => s.DayEnd)
            .Must((s, _) => !DayBounds(s, out var start, out var end) || end > start)
            .WithErrorCode("day_bounds").WithMessage("The day must end after it starts.");
        RuleFor(s => s.Rooms).NotEmpty().WithErrorCode("required").WithMessage("Add at least one room.");
        RuleFor(s => s.Sessions).NotEmpty().WithErrorCode("required").WithMessage("Add at least one session.");

        RuleForEach(s => s.Rooms).ChildRules(room =>
        {
            room.RuleFor(r => r.Name).NotEmpty().WithErrorCode("required").WithMessage("Name the room.");
            room.RuleFor(r => r.Capacity).GreaterThan(0).WithErrorCode("capacity").WithMessage("Capacity must be at least 1.");
        });

        RuleForEach(s => s.Tracks).ChildRules(track =>
        {
            track.RuleFor(t => t.Name).NotEmpty().WithErrorCode("required").WithMessage("Name the track.");
        });

        RuleForEach(s => s.Speakers).ChildRules(speaker =>
        {
            speaker.RuleFor(p => p.Name).NotEmpty().WithErrorCode("required").WithMessage("Name the speaker.");
        });

        RuleForEach(s => s.Sessions).ChildRules(session =>
        {
            session.RuleFor(x => x.Title).NotEmpty().WithErrorCode("required").WithMessage("Give the session a title.");
            session.RuleFor(x => x.DurationMinutes).InclusiveBetween(5, 480)
                .WithErrorCode("duration").WithMessage("Duration must be between 5 and 480 minutes.");
            session.RuleFor(x => x.Start).NotEmpty().WithErrorCode("unscheduled").WithMessage("Pick a start time.");
            session.RuleFor(x => x.RoomId).NotEmpty().When(x => x.Kind != SessionKind.Break)
                .WithErrorCode("unscheduled").WithMessage("Assign a room.");
            session.RuleFor(x => x.SpeakerIds).NotEmpty().When(x => x.Kind != SessionKind.Break)
                .WithErrorCode("no_speaker").WithMessage("Assign at least one speaker.");
        });

        RuleFor(s => s).Custom(CrossEntityRules);
    }

    private static bool DayBounds(Schedule s, out int start, out int end)
    {
        end = 0;
        return Time.TryParse(s.DayStart, out start) && Time.TryParse(s.DayEnd, out end);
    }

    private sealed record Slot(int Index, Session Session, int Start, int End)
    {
        public bool Overlaps(Slot other) => Start < other.End && other.Start < End;
    }

    private static void CrossEntityRules(Schedule s, ValidationContext<Schedule> context)
    {
        void Fail(string path, string code, string message) =>
            context.AddFailure(new ValidationFailure(path, message) { ErrorCode = code });

        var rooms = s.Rooms.ToDictionary(r => r.Id);
        var speakers = s.Speakers.ToDictionary(p => p.Id);

        // Duplicate room names.
        for (var i = 0; i < s.Rooms.Count; i++)
        {
            var name = s.Rooms[i].Name.Trim();
            if (name.Length > 0 && s.Rooms.Where((r, j) => j != i && string.Equals(r.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)).Any())
                Fail($"Rooms[{i}].Name", "duplicate_name", $"Another room is already called “{name}”.");
        }

        // Tracks nobody is using.
        for (var i = 0; i < s.Tracks.Count; i++)
        {
            if (s.Sessions.Count > 0 && s.Sessions.All(x => x.TrackId != s.Tracks[i].Id))
                Fail($"Tracks[{i}]", "empty_track", "This track has no sessions.");
        }

        if (s.Sessions.Count > 0 && s.Sessions.All(x => x.Kind != SessionKind.Keynote))
            Fail("", "missing_keynote", "The schedule needs a keynote.");

        // Room capacity.
        for (var i = 0; i < s.Sessions.Count; i++)
        {
            var session = s.Sessions[i];
            if (session.RoomId is not null && rooms.TryGetValue(session.RoomId, out var room)
                && room.Capacity > 0 && session.ExpectedAttendance > room.Capacity)
            {
                Fail($"Sessions[{i}].ExpectedAttendance", "over_capacity",
                    $"Expects {session.ExpectedAttendance} people but {RoomName(room)} holds {room.Capacity}.");
            }
        }

        var slots = s.Sessions
            .Select((session, index) => Time.TryParse(session.Start, out var start) && session.DurationMinutes > 0
                ? new Slot(index, session, start, start + session.DurationMinutes)
                : null)
            .OfType<Slot>()
            .ToList();

        if (DayBounds(s, out var dayStart, out var dayEnd) && dayEnd > dayStart)
        {
            foreach (var slot in slots.Where(x => x.Start < dayStart || x.End > dayEnd))
                Fail($"Sessions[{slot.Index}].Start", "outside_day", $"Runs outside the event day ({s.DayStart}–{s.DayEnd}).");
        }

        foreach (var a in slots)
        {
            foreach (var b in slots.Where(b => b.Index != a.Index && a.Overlaps(b)))
            {
                var other = string.IsNullOrWhiteSpace(b.Session.Title) ? "another session" : $"“{b.Session.Title}”";

                if (a.Session.RoomId is not null && a.Session.RoomId == b.Session.RoomId)
                {
                    var roomName = rooms.TryGetValue(a.Session.RoomId, out var room) ? RoomName(room) : "the same room";
                    Fail($"Sessions[{a.Index}].Start", "room_conflict", $"Overlaps with {other} in {roomName}.");
                }
                else if (b.Session.Kind == SessionKind.Keynote && a.Session.Kind is not (SessionKind.Break or SessionKind.Keynote))
                {
                    Fail($"Sessions[{a.Index}].Start", "keynote_clash", $"Clashes with the keynote {other}.");
                }

                foreach (var speakerId in a.Session.SpeakerIds.Intersect(b.Session.SpeakerIds))
                {
                    var who = speakers.TryGetValue(speakerId, out var speaker) && !string.IsNullOrWhiteSpace(speaker.Name)
                        ? speaker.Name
                        : "A speaker";
                    Fail($"Sessions[{a.Index}].SpeakerIds", "speaker_double_booked", $"{who} is also in {other} at the same time.");
                }
            }
        }
    }

    private static string RoomName(Room room) => string.IsNullOrWhiteSpace(room.Name) ? "the room" : room.Name;
}

/// <summary>
/// FluentValidation reports index-based paths ("Sessions[2].Start"). Indexes shift whenever
/// something is inserted or removed, so problems are re-keyed to stable entity ids here.
/// </summary>
public static partial class ProblemMapper
{
    [GeneratedRegex(@"^(?<collection>\w+)\[(?<index>\d+)\](\.(?<field>\w+))?$")]
    private static partial Regex ItemPath();

    public static IReadOnlyList<Problem> ToProblems(Schedule schedule, ValidationResult result) =>
        result.Errors.Select(failure => ToProblem(schedule, failure)).Distinct().ToList();

    private static Problem ToProblem(Schedule schedule, ValidationFailure failure)
    {
        var match = ItemPath().Match(failure.PropertyName ?? "");
        if (!match.Success)
        {
            var field = string.IsNullOrEmpty(failure.PropertyName) ? null : Camel(failure.PropertyName);
            return new Problem("event", null, field, failure.ErrorCode, failure.ErrorMessage);
        }

        var index = int.Parse(match.Groups["index"].Value);
        var (entityType, entityId) = match.Groups["collection"].Value switch
        {
            nameof(Schedule.Rooms) => ("room", schedule.Rooms[index].Id),
            nameof(Schedule.Tracks) => ("track", schedule.Tracks[index].Id),
            nameof(Schedule.Speakers) => ("speaker", schedule.Speakers[index].Id),
            nameof(Schedule.Sessions) => ("session", schedule.Sessions[index].Id),
            var other => throw new InvalidOperationException($"Unmapped collection '{other}'."),
        };
        var itemField = match.Groups["field"].Success ? Camel(match.Groups["field"].Value) : null;
        return new Problem(entityType, entityId, itemField, failure.ErrorCode, failure.ErrorMessage);
    }

    public static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
