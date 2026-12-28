namespace ONEVO.Application.Features.WorkManagement.Sprints.RepositoryInterfaces;

/// <summary>
/// Milestones (sprints) for Settings → Reports → Milestone progress, limited to the active projects the employee is an
/// active member of (the Projects screen's rule).
/// </summary>
public interface IMilestoneProgressReadRepository
{
    /// <summary>
    /// Every milestone of those projects whose dates overlap [from, to] (an open end counts as its start day), plus every
    /// Draft milestone (drafts have no dates yet). Each comes with its standard tasks (meeting and checklist tasks left
    /// out), its "started" time and its tasks_added log entries.
    /// </summary>
    Task<IReadOnlyList<MilestoneProgressItem>> ListForMemberAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);
}

public sealed record MilestoneProgressItem(
    Guid SprintId,
    Guid ProjectId,
    string Project,
    string Name,
    string? Goal,
    string Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? AchievedAt,
    Guid? CreatedByEmployeeId,
    DateTimeOffset? StartedAt,
    IReadOnlyList<MilestoneTaskFact> Tasks,
    IReadOnlyList<MilestoneTasksAdded> TasksAdded);

/// <summary>Complete = its status marks tasks complete, or progress is 100% (as in Task delivery).</summary>
public sealed record MilestoneTaskFact(Guid TaskId, bool Complete, DateOnly? DueDate);

/// <summary>One tasks_added activity entry: when, and the raw details JSON ({"taskIds": [...]}).</summary>
public sealed record MilestoneTasksAdded(DateTimeOffset OccurredAt, string? DetailsJson);
