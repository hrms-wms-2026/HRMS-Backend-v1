using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.TimeAttendance.Entities;

/// <summary>
/// A dated exception to an employee's regular schedule. A temporary shift covers StartsOn..EndsOn (inclusive) on its
/// own working days; a one-day change covers a single date and is a shift, or Off when ShiftId is null. A one-day
/// change wins over a temporary shift. The assignment planner keeps temporary shifts of one employee from overlapping.
/// </summary>
public sealed class EmployeeShiftOverride : ITenantOwnedEntity
{
    public const string KindTemporary = "temporary";
    public const string KindDay = "day";

    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Kind { get; set; } = KindTemporary;
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }

    /// <summary>Null means Off (one-day changes only).</summary>
    public Guid? ShiftId { get; set; }

    /// <summary>JSON array of ISO weekday numbers a temporary shift is worked on; "[]" for a one-day change.</summary>
    public string WorkingDays { get; set; } = "[]";

    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    public bool IsDay => Kind == KindDay;
    public bool Covers(DateOnly date) => StartsOn <= date && date <= EndsOn;
    public bool Overlaps(DateOnly from, DateOnly? to) => EndsOn >= from && (to is not { } end || StartsOn <= end);
}
