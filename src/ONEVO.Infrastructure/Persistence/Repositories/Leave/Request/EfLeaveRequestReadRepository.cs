using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using Microsoft.EntityFrameworkCore;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Request;

public sealed class EfLeaveRequestReadRepository(ApplicationDbContext db) : ILeaveRequestReadRepository
{
    public Task<IReadOnlyList<LeaveRequest>> ListApprovedCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default) =>
        ListCoveringAsync(tenantId, employeeIds, from, to, Covering.Approved, ct);

    public Task<IReadOnlyList<LeaveRequest>> ListPendingCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default) =>
        ListCoveringAsync(tenantId, employeeIds, from, to, Covering.Pending, ct);

    public Task<IReadOnlyList<LeaveRequest>> ListPartiallyCancelledCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default) =>
        ListCoveringAsync(tenantId, employeeIds, from, to, Covering.PartiallyCancelled, ct);

    public async Task<IReadOnlyList<LeaveApprovalReportRequest>> ListApprovalsForReportAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0 || from >= to)
            return Array.Empty<LeaveApprovalReportRequest>();

        var ids = employeeIds.Distinct().ToList();
        var (fromUtc, toUtc) = (from.ToUniversalTime(), to.ToUniversalTime());
        var rows = await (
            from request in db.LeaveRequests.AsNoTracking()
            join leaveType in db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            join version in db.LeavePolicyVersions.AsNoTracking() on request.LeavePolicyVersionId equals (Guid?)version.Id into versions
            from version in versions.DefaultIfEmpty()
            where request.TenantId == tenantId
                  && ids.Contains(request.EmployeeId)
                  && request.CreatedAt >= fromUtc
                  && request.CreatedAt < toUtc
            select new { request, TypeName = leaveType.Name, Mode = version != null ? version.ApprovalMode : null })
            .ToListAsync(ct);
        if (rows.Count == 0)
            return Array.Empty<LeaveApprovalReportRequest>();

        var requestIds = rows.Select(r => r.request.Id).ToList();
        var approvers = (await db.LeaveRequestApprovers.AsNoTracking()
                .Where(a => a.TenantId == tenantId && requestIds.Contains(a.LeaveRequestId))
                .ToListAsync(ct))
            .ToLookup(a => a.LeaveRequestId);

        return rows.Select(r => new LeaveApprovalReportRequest(
                r.request,
                r.TypeName,
                r.Mode,
                approvers[r.request.Id].OrderBy(a => a.SequenceOrder).ThenBy(a => a.DecidedAt ?? DateTimeOffset.MaxValue).ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<LeaveReportRequestRow>> ListForReportAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0 || from > to)
            return Array.Empty<LeaveReportRequestRow>();

        var fromStart = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var toExclusive = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var rows = await (
            from request in db.LeaveRequests.AsNoTracking()
            join leaveType in db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            join approver in db.Employees.AsNoTracking() on request.ApprovedBy equals (Guid?)approver.Id into approvers
            from approver in approvers.DefaultIfEmpty()
            where request.TenantId == tenantId
                  && employeeIds.Contains(request.EmployeeId)
                  && request.StartAt < toExclusive
                  && request.EndAt > fromStart
            select new
            {
                request,
                TypeName = leaveType.Name,
                TypeIsPaid = leaveType.IsPaid,
                ApproverFirst = approver != null ? approver.FirstName : null,
                ApproverLast = approver != null ? approver.LastName : null,
            })
            .ToListAsync(ct);
        if (rows.Count == 0)
            return Array.Empty<LeaveReportRequestRow>();

        var requestIds = rows.Select(r => r.request.Id).ToList();
        var allocations = (await db.LeaveRequestDayAllocations.AsNoTracking()
                .Where(a => a.TenantId == tenantId && requestIds.Contains(a.LeaveRequestId))
                .ToListAsync(ct))
            .ToLookup(a => a.LeaveRequestId);

        return rows.Select(r => new LeaveReportRequestRow(
                r.request,
                r.TypeName,
                r.TypeIsPaid,
                r.ApproverFirst is null && r.ApproverLast is null
                    ? null
                    : $"{r.ApproverFirst} {r.ApproverLast}".Trim(),
                allocations[r.request.Id].OrderBy(a => a.LeaveDate).ToList()))
            .ToList();
    }

    private enum Covering { Approved, Pending, PartiallyCancelled }

    private async Task<IReadOnlyList<LeaveRequest>> ListCoveringAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly from,
        DateOnly to,
        Covering covering,
        CancellationToken ct)
    {
        var partiallyCancelled = covering == Covering.PartiallyCancelled;
        var pending = covering == Covering.Pending;
        if (employeeIds.Count == 0 || from > to)
            return Array.Empty<LeaveRequest>();

        var fromStart = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var toExclusive = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        return await db.LeaveRequests
            .AsNoTracking()
            .Where(request => request.TenantId == tenantId
                && employeeIds.Contains(request.EmployeeId)
                && (partiallyCancelled
                    ? request.Status == LeaveRequestStatuses.Cancelled && request.PartialCancelEffectiveDate != null
                    : pending
                        ? request.Status == LeaveRequestStatuses.Pending
                        : request.Status == LeaveRequestStatuses.Approved)
                && request.StartAt < toExclusive
                && request.EndAt > fromStart)
            .OrderBy(request => request.EmployeeId)
            .ThenBy(request => request.StartAt)
            .ThenBy(request => request.EndAt)
            .ToListAsync(ct);
    }
}
