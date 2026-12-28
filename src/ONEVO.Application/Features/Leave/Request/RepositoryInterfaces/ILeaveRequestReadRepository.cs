using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;

public interface ILeaveRequestReadRepository
{
    /// <summary>Every request (any status) of the given employees whose StartAt..EndAt overlaps [from, to] in UTC
    /// days, with its leave type, the approving employee's name and all of its day allocations (active and
    /// cancelled). One batched read for the Leave taken report.</summary>
    Task<IReadOnlyList<LeaveReportRequestRow>> ListForReportAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);

    /// <summary>Every request (any status) of the given employees submitted (CreatedAt) in [from, to), with its leave
    /// type name, the approval mode of the policy version it was booked under (null when it has none) and all of its
    /// approver rows. One batched read for the Leave approvals report.</summary>
    Task<IReadOnlyList<LeaveApprovalReportRequest>> ListApprovalsForReportAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default);

    Task<IReadOnlyList<LeaveRequest>> ListApprovedCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);

    /// <summary>Cancelled requests that were cancelled only from <c>PartialCancelEffectiveDate</c> on (a partial cancel
    /// sets Status = cancelled), so the days before that date are still taken. Same overlap rule as
    /// <see cref="ListApprovedCoveringAsync"/>.</summary>
    /// <summary>Pending requests overlapping the range (same overlap rule as <see cref="ListApprovedCoveringAsync"/>):
    /// the team planner shows them as pending leave, never reducing capacity.</summary>
    Task<IReadOnlyList<LeaveRequest>> ListPendingCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);

    Task<IReadOnlyList<LeaveRequest>> ListPartiallyCancelledCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default);
}

public sealed record LeaveReportRequestRow(
    LeaveRequest Request,
    string LeaveTypeName,
    bool LeaveTypeIsPaid,
    string? ApprovedByName,
    IReadOnlyList<LeaveRequestDayAllocation> Allocations);

public sealed record LeaveApprovalReportRequest(
    LeaveRequest Request,
    string LeaveTypeName,
    string? ApprovalMode,
    IReadOnlyList<LeaveRequestApprover> Approvers);
