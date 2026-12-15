using FluentValidation;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

/// <summary>The schedule fields shared by the add and update commands.</summary>
public interface IEmployeeWorkScheduleInput
{
    DateOnly EffectiveFrom { get; }
    bool UsesCompanyDefault { get; }
    TimeOnly? Start { get; }
    TimeOnly? End { get; }
    int? BreakMinutes { get; }
    IReadOnlyList<int> WorkingDays { get; }
}

/// <summary>
/// Shape rules, matching the legal entity rules clock-in honours: start and end set, start before end
/// (overnight shifts are not supported), break zero or more and shorter than the shift, at least one
/// working day (ISO 1 = Monday ... 7 = Sunday). A "company default" change ignores every time field and
/// the working days - it follows the legal entity. The date rules (today or later, one change per date)
/// need the legal entity's local today, so the handlers check them.
/// </summary>
internal sealed class EmployeeWorkScheduleInputRules : AbstractValidator<IEmployeeWorkScheduleInput>
{
    public EmployeeWorkScheduleInputRules()
    {
        RuleFor(x => x.EffectiveFrom).NotEqual(default(DateOnly)).WithMessage("Choose a start date.");

        When(x => !x.UsesCompanyDefault, () =>
        {
            RuleFor(x => x.Start).NotNull().WithMessage("Start time is required.");
            RuleFor(x => x.End).NotNull().WithMessage("End time is required.");

            RuleFor(x => x)
                .Must(x => x.Start!.Value < x.End!.Value)
                .When(x => x.Start is not null && x.End is not null)
                .WithName("Start")
                .OverridePropertyName("Start")
                .WithMessage("Start time must be before end time.");

            RuleFor(x => x.BreakMinutes)
                .GreaterThanOrEqualTo(0).WithMessage("Break can't be negative.")
                .When(x => x.BreakMinutes is not null);

            RuleFor(x => x.BreakMinutes)
                .Must((x, minutes) => minutes!.Value < ShiftMinutes(x))
                .When(x => x.BreakMinutes is >= 0 && x.Start is not null && x.End is not null && x.Start < x.End)
                .WithMessage("Break must be shorter than the shift.");

            RuleFor(x => x.WorkingDays)
                .NotEmpty().WithMessage("Choose at least one working day.");

            RuleForEach(x => x.WorkingDays)
                .InclusiveBetween(1, 7).WithMessage("Working days must be between 1 (Monday) and 7 (Sunday).")
                .OverridePropertyName("WorkingDays");
        });
    }

    private static double ShiftMinutes(IEmployeeWorkScheduleInput x) => (x.End!.Value - x.Start!.Value).TotalMinutes;
}
