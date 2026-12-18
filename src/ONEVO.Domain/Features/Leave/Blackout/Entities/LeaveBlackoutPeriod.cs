using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.Leave.Blackout.Entities;

/// <summary>
/// A company blackout (MTG-12): days HR sets once, such as year-end closing or audit week. Unlike a policy blackout
/// (<c>LeavePolicyBlackoutPeriod</c>, a hard block) it only warns: the employee can still submit and the approver
/// decides (DEC-130). Approved leave inside it is never cancelled (DEC-131).
/// Scope (DEC-134): the whole tenant by default; each non-empty id list narrows it, an empty list means all.
/// </summary>
public class LeaveBlackoutPeriod : BaseEntity
{
    public const int NameMaxLength = 100;
    public const int ReasonMaxLength = 200;

    public string Name { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string? Reason { get; set; }
    public Guid[] LegalEntityIds { get; set; } = [];
    public Guid[] DepartmentIds { get; set; } = [];
    public Guid[] LeaveTypeIds { get; set; } = [];
    public bool IsActive { get; set; } = true;
}
