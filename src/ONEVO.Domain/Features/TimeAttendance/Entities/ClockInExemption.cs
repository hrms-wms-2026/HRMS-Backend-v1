using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.TimeAttendance.Entities;

/// <summary>
/// A period in which one employee did not have to clock in, because their work mode has
/// <see cref="WorkMode.ClockInRequired"/> = false. EndsOn is inclusive; null = still running. Kept as history so
/// changing someone's work mode (or the mode itself) never re-judges the days before the change.
/// </summary>
public sealed class ClockInExemption : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }

    public bool Covers(DateOnly date) => StartsOn <= date && (EndsOn is not { } end || date <= end);
}
