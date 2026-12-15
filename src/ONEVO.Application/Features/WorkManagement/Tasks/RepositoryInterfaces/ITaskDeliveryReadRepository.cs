namespace ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;

/// <summary>
/// Read model for Settings → Reports → Task delivery. Standard tasks only (no meetings, no onboarding/offboarding
/// checklist items), not deleted, assigned to one of the given employees. Callers apply their own visibility rule to
/// the employee ids they pass.
/// </summary>
public interface ITaskDeliveryReadRepository
{
    /// <summary>
    /// The employees' tasks that are open now, or that were completed between <paramref name="completedFrom"/> and
    /// <paramref name="completedTo"/> (inclusive). A task is complete when its status marks tasks complete or its
    /// progress is 100%, as on the task board.
    /// </summary>
    Task<IReadOnlyList<TaskDeliveryItem>> ListAssignedTasksAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateTimeOffset completedFrom,
        DateTimeOffset completedTo,
        CancellationToken ct = default);
}

public sealed record TaskDeliveryItem(
    Guid TaskId,
    Guid ProjectId,
    string Project,
    Guid AssigneeId,
    bool IsComplete,
    DateOnly? DueDate,
    DateTimeOffset? CompletedAt,
    int? StoryPoints);
