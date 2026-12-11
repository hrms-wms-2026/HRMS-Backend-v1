namespace ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;

/// <summary>One task for the Project hours report. A task has at most one assignee (ix_task_assignments_one_per_task);
/// Status is null when the task's status row is missing.</summary>
public sealed record TaskHoursDetail(
    Guid TaskId,
    string ShortId,
    string Title,
    Guid ProjectId,
    string Project,
    string? Sprint,
    string? Status,
    bool IsComplete,
    DateOnly? DueDate,
    DateTimeOffset? CompletedAt,
    decimal? EstimatedHours,
    Guid? AssigneeId);

/// <summary>A clocking session on a task, by anyone.</summary>
public sealed record TaskHoursSession(Guid TaskId, DateTimeOffset ClockIn, DateTimeOffset? ClockOut);

/// <summary>Batched reads for Settings → Reports → Project hours: one query per call, never per task.</summary>
public interface ITaskHoursReadRepository
{
    /// <summary>The given non-deleted tasks (meeting tasks excluded by the default filters) with project, sprint, status
    /// and assignee.</summary>
    Task<IReadOnlyDictionary<Guid, TaskHoursDetail>> GetTasksAsync(Guid tenantId, IReadOnlyCollection<Guid> taskIds,
        CancellationToken ct = default);

    /// <summary>Every non-deleted clocking session on the given tasks, by any employee and at any time, so the total logged
    /// can be compared with the task's estimate.</summary>
    Task<IReadOnlyList<TaskHoursSession>> ListSessionsForTasksAsync(Guid tenantId, IReadOnlyCollection<Guid> taskIds,
        CancellationToken ct = default);
}
