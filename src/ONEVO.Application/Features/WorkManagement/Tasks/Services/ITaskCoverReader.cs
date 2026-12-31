namespace ONEVO.Application.Features.WorkManagement.Tasks.Services;

/// <summary>
/// Who stands in for a task's owner today. A cover counts only while all of this is true: the cover person accepted, the
/// owner's time off is approved, today is inside both the cover and the time off, the owner still has the task, and the
/// cover person is not away themselves. It is worked out on every call, so a cancelled or shortened time off, or a
/// reassigned task, ends it at once.
/// </summary>
public interface ITaskCoverReader
{
    Task<bool> IsCoveringAsync(Guid tenantId, Guid taskId, Guid employeeId, CancellationToken ct = default);

    /// <summary>Every task this person covers today.</summary>
    Task<IReadOnlySet<Guid>> ListCoveredTaskIdsAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default);
}
