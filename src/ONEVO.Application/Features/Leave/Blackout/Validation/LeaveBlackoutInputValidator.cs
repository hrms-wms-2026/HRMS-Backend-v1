using FluentValidation;
using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Application.Features.Leave.Blackout.Validation;

/// <summary>The fields the create and update blackout commands share.</summary>
public interface ILeaveBlackoutInput
{
    string Name { get; }
    DateOnly StartDate { get; }
    DateOnly EndDate { get; }
    string? Reason { get; }
    IReadOnlyList<Guid>? LegalEntityIds { get; }
    IReadOnlyList<Guid>? DepartmentIds { get; }
    IReadOnlyList<Guid>? LeaveTypeIds { get; }
}

public static class LeaveBlackoutLimits
{
    /// <summary>Longest blackout, and longest impact / calendar query range.</summary>
    public const int MaxRangeDays = 366;
    public const int MaxScopeIds = 100;
}

public abstract class LeaveBlackoutInputValidator<T> : AbstractValidator<T> where T : ILeaveBlackoutInput
{
    protected LeaveBlackoutInputValidator()
    {
        RuleFor(x => x.Name).Must(n => !string.IsNullOrWhiteSpace(n))
            .WithMessage("Name is required.");
        RuleFor(x => x.Name).MaximumLength(LeaveBlackoutPeriod.NameMaxLength)
            .WithMessage($"Name cannot exceed {LeaveBlackoutPeriod.NameMaxLength} characters.");
        RuleFor(x => x.Reason).MaximumLength(LeaveBlackoutPeriod.ReasonMaxLength)
            .WithMessage($"Reason cannot exceed {LeaveBlackoutPeriod.ReasonMaxLength} characters.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate)
            .WithMessage("End date must be on or after the start date.");
        RuleFor(x => x).Must(x => x.EndDate.DayNumber - x.StartDate.DayNumber < LeaveBlackoutLimits.MaxRangeDays)
            .WithName("EndDate")
            .WithMessage($"A blackout can last at most {LeaveBlackoutLimits.MaxRangeDays} days.");
        RuleFor(x => x.LegalEntityIds).Must(BeValidIds).WithMessage("Legal entities must be distinct, non-empty ids (at most 100).");
        RuleFor(x => x.DepartmentIds).Must(BeValidIds).WithMessage("Departments must be distinct, non-empty ids (at most 100).");
        RuleFor(x => x.LeaveTypeIds).Must(BeValidIds).WithMessage("Time off types must be distinct, non-empty ids (at most 100).");
    }

    private static bool BeValidIds(IReadOnlyList<Guid>? ids)
        => ids is null
            || (ids.Count <= LeaveBlackoutLimits.MaxScopeIds && !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Count);
}
