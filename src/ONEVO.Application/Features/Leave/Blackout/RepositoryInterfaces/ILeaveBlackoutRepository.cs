using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;

/// <summary>A pending or approved leave request whose dates overlap a blackout (impact check, DEC-131).</summary>
public sealed record LeaveBlackoutImpactRow(
    Guid RequestId,
    Guid EmployeeId,
    string EmployeeName,
    Guid? LegalEntityId,
    Guid? DepartmentId,
    Guid LeaveTypeId,
    string LeaveTypeName,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string Status);

public interface ILeaveBlackoutRepository
{
    Task<IReadOnlyList<LeaveBlackoutPeriod>> ListAsync(Guid tenantId, bool includeInactive, CancellationToken ct = default);

    /// <summary>Tracked, for update and deactivate.</summary>
    Task<LeaveBlackoutPeriod?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default);

    /// <summary>Active blackouts overlapping the dates (inclusive). Scope is matched by the caller (LeaveBlackoutRules).</summary>
    Task<IReadOnlyList<LeaveBlackoutPeriod>> ListActiveOverlappingAsync(
        Guid tenantId, DateOnly start, DateOnly end, CancellationToken ct = default);

    /// <summary>Pending and approved requests overlapping the dates (UTC calendar days). Scope is matched by the caller.</summary>
    Task<IReadOnlyList<LeaveBlackoutImpactRow>> ListOverlappingRequestsAsync(
        Guid tenantId, DateOnly start, DateOnly end, CancellationToken ct = default);

    Task AddAsync(LeaveBlackoutPeriod blackout, CancellationToken ct = default);

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
