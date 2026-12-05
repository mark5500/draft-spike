using FluentValidation;
using Scheduler.Api.Domain;

namespace Scheduler.Api.Validation;

// Structural validation: is this entity well-formed enough to store at all?
// A failure here rejects the patch (HTTP 400) and nothing is saved.
// "Required" is deliberately NOT checked here: drafts may be incomplete, and
// ScheduleValidator reports that as a problem on the draft instead.

internal static class StructuralRules
{
    public static IRuleBuilderOptions<T, string?> ShortText<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(120);

    public static IRuleBuilderOptions<T, string?> TimeOfDay<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(v => v is null || Time.TryParse(v, out _)).WithMessage("Use a 24-hour time like 09:30.");

    public static IRuleBuilderOptions<T, int> Count<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(0, 100_000);
}

public sealed class EventRules : AbstractValidator<EventDetails>
{
    public EventRules()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.DayStart).TimeOfDay();
        RuleFor(x => x.DayEnd).TimeOfDay();
    }
}

public sealed class RoomRules : AbstractValidator<Room>
{
    public RoomRules()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Capacity).Count();
    }
}

public sealed class TrackRules : AbstractValidator<Track>
{
    public TrackRules()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Color).Matches("^#[0-9a-fA-F]{6}$").WithMessage("Use a hex colour like #3b82f6.");
    }
}

public sealed class SpeakerRules : AbstractValidator<Speaker>
{
    public SpeakerRules()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Company).ShortText();
    }
}

public sealed class SessionRules : AbstractValidator<Session>
{
    public SessionRules()
    {
        RuleFor(x => x.Title).ShortText();
        RuleFor(x => x.Start).TimeOfDay();
        RuleFor(x => x.DurationMinutes).InclusiveBetween(0, 24 * 60);
        RuleFor(x => x.ExpectedAttendance).Count();
    }
}
