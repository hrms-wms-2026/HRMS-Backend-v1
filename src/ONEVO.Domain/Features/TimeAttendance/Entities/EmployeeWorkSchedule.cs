using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.TimeAttendance.Entities;

/// <summary>
/// Effective-dated personal work schedule for one employee. The row with the latest EffectiveFrom on or
/// before a date applies on that date. UsesCompanyDefault = true means "follow the legal entity's hours"
/// from that date (Start/End/BreakMinutes are then null).
/// </summary>
public sealed class EmployeeWorkSchedule : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public bool UsesCompanyDefault { get; set; }

    /// <summary>Set when this is a regular shift. The hours then come from the shift's <see cref="ShiftTime"/> rows and
    /// Start, End and BreakMinutes stay null; only the working days are kept here.</summary>
    public Guid? ShiftId { get; set; }

    public TimeOnly? Start { get; set; }
    public TimeOnly? End { get; set; }
    public int? BreakMinutes { get; set; }

    /// <summary>JSON array of ISO weekday numbers (1 = Monday ... 7 = Sunday).</summary>
    public string WorkingDays { get; set; } = "[1,2,3,4,5]";

    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}
