using FluentValidation;
using FluentValidation.Results;
using Scheduler.Api.Domain;

namespace Scheduler.Api.Validation;

// Structural validation: is this command well-formed enough to apply at all?
// A failure here rejects the command (HTTP 400) and nothing is saved.
// "Required" is deliberately NOT checked here: drafts may be incomplete, and
// ScheduleValidator reports that as a problem on the draft instead.

internal static class StructuralRules
{
    public static IRuleBuilderOptions<T, string?> ShortText<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(120);

    public static IRuleBuilderOptions<T, string?> TimeOfDay<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(v => v is null || Time.TryParse(v, out _)).WithMessage("Use a 24-hour time like 09:30.");

    public static IRuleBuilderOptions<T, string?> HexColor<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Matches("^#[0-9a-fA-F]{6}$").WithMessage("Use a hex colour like #3b82f6.");

    public static IRuleBuilderOptions<T, int?> Count<T>(this IRuleBuilder<T, int?> rule) =>
        rule.InclusiveBetween(0, 100_000);
}

public sealed class UpdateEventValidator : AbstractValidator<UpdateEvent>
{
    public UpdateEventValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.DayStart).TimeOfDay();
        RuleFor(x => x.DayEnd).TimeOfDay();
    }
}

public sealed class AddRoomValidator : AbstractValidator<AddRoom>
{
    public AddRoomValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Capacity).InclusiveBetween(0, 100_000);
    }
}

public sealed class UpdateRoomValidator : AbstractValidator<UpdateRoom>
{
    public UpdateRoomValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Capacity).Count();
    }
}

public sealed class AddTrackValidator : AbstractValidator<AddTrack>
{
    public AddTrackValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Color).HexColor();
    }
}

public sealed class UpdateTrackValidator : AbstractValidator<UpdateTrack>
{
    public UpdateTrackValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Color).HexColor();
    }
}

public sealed class AddSpeakerValidator : AbstractValidator<AddSpeaker>
{
    public AddSpeakerValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Company).ShortText();
    }
}

public sealed class UpdateSpeakerValidator : AbstractValidator<UpdateSpeaker>
{
    public UpdateSpeakerValidator()
    {
        RuleFor(x => x.Name).ShortText();
        RuleFor(x => x.Company).ShortText();
    }
}

public sealed class AddSessionValidator : AbstractValidator<AddSession>
{
    public AddSessionValidator()
    {
        RuleFor(x => x.Title).ShortText();
        RuleFor(x => x.Start).TimeOfDay();
        RuleFor(x => x.DurationMinutes).InclusiveBetween(0, 24 * 60);
        RuleFor(x => x.ExpectedAttendance).InclusiveBetween(0, 100_000);
    }
}

public sealed class UpdateSessionValidator : AbstractValidator<UpdateSession>
{
    public UpdateSessionValidator()
    {
        RuleFor(x => x.Title).ShortText();
        RuleFor(x => x.DurationMinutes).InclusiveBetween(0, 24 * 60);
        RuleFor(x => x.ExpectedAttendance).Count();
    }
}

public sealed class ScheduleSessionValidator : AbstractValidator<ScheduleSession>
{
    public ScheduleSessionValidator()
    {
        RuleFor(x => x.Start).TimeOfDay();
    }
}

/// <summary>Finds the validator for a command's runtime type. Commands with nothing to check have none.</summary>
public sealed class CommandValidator
{
    private readonly Dictionary<Type, IValidator> _validators = new()
    {
        [typeof(UpdateEvent)] = new UpdateEventValidator(),
        [typeof(AddRoom)] = new AddRoomValidator(),
        [typeof(UpdateRoom)] = new UpdateRoomValidator(),
        [typeof(AddTrack)] = new AddTrackValidator(),
        [typeof(UpdateTrack)] = new UpdateTrackValidator(),
        [typeof(AddSpeaker)] = new AddSpeakerValidator(),
        [typeof(UpdateSpeaker)] = new UpdateSpeakerValidator(),
        [typeof(AddSession)] = new AddSessionValidator(),
        [typeof(UpdateSession)] = new UpdateSessionValidator(),
        [typeof(ScheduleSession)] = new ScheduleSessionValidator(),
    };

    public IReadOnlyList<ValidationFailure> Validate(DraftCommand command) =>
        _validators.TryGetValue(command.GetType(), out var validator)
            ? validator.Validate(new ValidationContext<object>(command)).Errors
            : [];
}
