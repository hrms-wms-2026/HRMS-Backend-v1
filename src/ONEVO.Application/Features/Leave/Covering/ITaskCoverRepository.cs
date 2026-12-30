using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Covering;

/// <summary>An open task its owner would leave behind: due while they are away.</summary>
public sealed record CoverableTask(Guid TaskId, string ShortId, string Title, DateOnly DueDate, Guid ProjectId, string ProjectName, Guid ProjectLeadId);

/// <summary>One cover with its tasks and the time off it belongs to. <see cref="Cover"/> and <see cref="Request"/> are tracked.</summary>
public sealed record TaskCoverRow(LeaveTaskCover Cover, LeaveRequest Request, IReadOnlyList<CoverableTask> Tasks);

public interface ITaskCoverRepository
{
    /// <summary>The employee's open tasks due from <paramref name="from"/> to <paramref name="to"/>. No meetings and no
    /// onboarding or offboarding checklists: those cannot be handed to a colleague.</summary>
    Task<IReadOnlyList<CoverableTask>> ListTasksDueAsync(Guid tenantId, Guid employeeId, DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<TaskCoverRow?> GetAsync(Guid tenantId, Guid coverId, CancellationToken ct = default);

    /// <summary>Every cover of one time off, first asked first.</summary>
    Task<IReadOnlyList<TaskCoverRow>> ListForRequestAsync(Guid tenantId, Guid requestId, CancellationToken ct = default);

    /// <summary>Covers this person was asked for or accepted, touching these days, whose time off is still wanted.</summary>
    Task<IReadOnlyList<TaskCoverRow>> ListOpenForPersonAsync(Guid tenantId, Guid employeeId, DateOnly from, DateOnly to, CancellationToken ct = default);

    Task<IReadOnlyList<TaskCoverRow>> ListAskedAsync(Guid tenantId, Guid employeeId, DateTimeOffset since, CancellationToken ct = default);

    Task<int> CountWaitingAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default);

    /// <summary>Everyone with approved time off that touches this period.</summary>
    Task<IReadOnlySet<Guid>> ListAwayAsync(Guid tenantId, DateTimeOffset startAt, DateTimeOffset endAt, CancellationToken ct = default);

    Task AddAsync(LeaveTaskCover cover, IReadOnlyCollection<Guid> taskIds, CancellationToken ct = default);
}
