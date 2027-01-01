using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

/// <summary>Who is assigned to a task. HR-availability-check enrichment deferred - see plan Global Constraints.
/// TenantId is copied from the task (SEC-00 finding 2), so RLS and the EF tenant filter cover this table.</summary>
public class TaskAssignment : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid TaskId { get; set; }
    public Guid UserId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid AssignedById { get; set; }
    public DateTimeOffset AssignedAt { get; set; }
}
