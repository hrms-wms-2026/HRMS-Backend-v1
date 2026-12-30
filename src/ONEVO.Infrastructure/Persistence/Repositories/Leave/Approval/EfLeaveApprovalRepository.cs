using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Leave.Approval.Helpers;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Approval.Services;
using ONEVO.Application.Features.Leave.Entitlement.Mappers;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Domain.Features.Leave.BalanceAudit.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.Storage.File.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Approval;

public class EfLeaveApprovalRepository : ILeaveApprovalRepository
{
    private readonly ApplicationDbContext _db;
    private readonly ILeavePolicyResolver _policies;

    public EfLeaveApprovalRepository(ApplicationDbContext db, ILeavePolicyResolver policies)
    {
        _db = db;
        _policies = policies;
    }

    public async Task<int> CountActionableAsync(Guid tenantId, Guid approverEmployeeId, CancellationToken ct = default)
    {
        var versioned =
            from current in _db.LeaveRequestApprovers.AsNoTracking()
            join request in _db.LeaveRequests.AsNoTracking() on current.LeaveRequestId equals request.Id
            join version in _db.LeavePolicyVersions.AsNoTracking() on request.LeavePolicyVersionId equals version.Id
            where current.TenantId == tenantId
                && request.TenantId == tenantId
                && version.TenantId == tenantId
                && current.ApproverEmployeeId == approverEmployeeId
                && current.Status == LeaveRequestApproverStatuses.Pending
                && request.Status == LeaveRequestStatuses.Pending
                && (version.ApprovalMode != LeaveApprovalModes.InOrder
                    || !_db.LeaveRequestApprovers.AsNoTracking().Any(other =>
                        other.TenantId == tenantId
                        && other.LeaveRequestId == request.Id
                        && other.Status == LeaveRequestApproverStatuses.Pending
                        && other.SequenceOrder < current.SequenceOrder))
            select request.Id;

        var count = await versioned.Distinct().CountAsync(ct);

        // Old requests created before policy-version pinning still need the resolver used by the decision path - the
        // same answer as GetStateAsync + LeavePendingApprovals.IsActionable per request, read in three batches instead
        // of about fifteen queries per request (Task 00a).
        var legacy = await (
            from current in _db.LeaveRequestApprovers.AsNoTracking()
            join request in _db.LeaveRequests.AsNoTracking() on current.LeaveRequestId equals request.Id
            join employee in _db.Employees.AsNoTracking() on request.EmployeeId equals employee.Id
            join leaveType in _db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            where current.TenantId == tenantId
                && request.TenantId == tenantId
                && employee.TenantId == tenantId
                && leaveType.TenantId == tenantId
                && request.LeavePolicyVersionId == null
                && current.ApproverEmployeeId == approverEmployeeId
                && current.Status == LeaveRequestApproverStatuses.Pending
                && request.Status == LeaveRequestStatuses.Pending
            select new { request.Id, request.EmployeeId, request.LeaveTypeId, request.StartAt }).Distinct().ToListAsync(ct);
        if (legacy.Count == 0)
            return count;

        var legacyIds = legacy.Select(r => r.Id).ToList();
        var rowsByRequest = (await _db.LeaveRequestApprovers.AsNoTracking()
                .Where(a => a.TenantId == tenantId && legacyIds.Contains(a.LeaveRequestId))
                .Select(a => new { a.LeaveRequestId, a.ApproverEmployeeId, a.SequenceOrder, a.Status })
                .ToListAsync(ct))
            .ToLookup(a => a.LeaveRequestId, a => new ApprovalModeRow(a.ApproverEmployeeId, a.SequenceOrder, a.Status));
        LeavePolicyLookup Lookup(Guid employeeId, Guid leaveTypeId, DateTimeOffset startAt)
            => new(employeeId, leaveTypeId, DateOnly.FromDateTime(startAt.UtcDateTime));
        var policies = await _policies.ResolveManyAsync(
            tenantId, legacy.Select(r => Lookup(r.EmployeeId, r.LeaveTypeId, r.StartAt)).ToList(), ct);

        foreach (var request in legacy)
        {
            var approvalMode = policies.GetValueOrDefault(Lookup(request.EmployeeId, request.LeaveTypeId, request.StartAt))?.Version.ApprovalMode;
            if (approvalMode is not null
                && LeaveApprovalModeEvaluator.IsActionable(approvalMode, rowsByRequest[request.Id].ToList(), approverEmployeeId))
                count++;
        }
        return count;
    }

    public async Task<LeaveApprovalState?> GetStateAsync(Guid tenantId, Guid requestId, CancellationToken ct = default)
    {
        var request = await _db.LeaveRequests
            .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == requestId, ct);
        if (request is null)
            return null;

        var employee = await _db.Employees.AsNoTracking()
            .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == request.EmployeeId, ct);
        if (employee is null)
            return null;

        var leaveType = await _db.LeaveTypes.AsNoTracking()
            .SingleOrDefaultAsync(x => x.TenantId == tenantId && x.Id == request.LeaveTypeId, ct);
        if (leaveType is null)
            return null;

        var entitlement = await _db.LeaveEntitlements
            .SingleOrDefaultAsync(x =>
                x.TenantId == tenantId &&
                x.EmployeeId == request.EmployeeId &&
                x.LeaveTypeId == request.LeaveTypeId &&
                x.Year == request.StartAt.Year, ct);

        var approvers = await _db.LeaveRequestApprovers
            .Where(x => x.TenantId == tenantId && x.LeaveRequestId == request.Id)
            .OrderBy(x => x.SequenceOrder)
            .ThenBy(x => x.Id)
            .ToListAsync(ct);

        string? approvalMode;
        if (request.LeavePolicyVersionId is { } versionId)
        {
            approvalMode = await _db.LeavePolicyVersions.AsNoTracking()
                .Where(v => v.TenantId == tenantId && v.Id == versionId)
                .Select(v => v.ApprovalMode)
                .SingleOrDefaultAsync(ct);
        }
        else
        {
            var policy = await _policies.ResolveAsync(
                tenantId, employee.Id, request.LeaveTypeId, DateOnly.FromDateTime(request.StartAt.UtcDateTime), ct);
            approvalMode = policy?.Version.ApprovalMode;
        }

        return new LeaveApprovalState(
            request,
            entitlement,
            employee,
            leaveType.Name,
            leaveType.Code,
            approvalMode,
            approvers);
    }

    public async Task<IReadOnlyList<LeavePendingApprovalListRow>> ListPendingForApproverAsync(
        Guid tenantId,
        Guid approverEmployeeId,
        LeaveApprovalListFilter filter,
        CancellationToken ct = default)
    {
        var query =
            from approver in _db.LeaveRequestApprovers.AsNoTracking()
            join request in _db.LeaveRequests.AsNoTracking() on approver.LeaveRequestId equals request.Id
            join employee in _db.Employees.AsNoTracking() on request.EmployeeId equals employee.Id
            join leaveType in _db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            where approver.TenantId == tenantId
                && request.TenantId == tenantId
                && approver.ApproverEmployeeId == approverEmployeeId
                && approver.Status == LeaveRequestApproverStatuses.Pending
                && request.Status == LeaveRequestStatuses.Pending
            select new { request, employee, leaveType };

        if (filter.LegalEntityId is { } legalEntityId)
            query = query.Where(x => x.employee.LegalEntityId == legalEntityId);
        if (filter.DepartmentId is { } departmentId)
            query = query.Where(x => x.employee.DepartmentId == departmentId);
        if (filter.LeaveTypeId is { } leaveTypeId)
            query = query.Where(x => x.request.LeaveTypeId == leaveTypeId);
        if (filter.FromDate is { } from)
        {
            var fromStart = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(x => x.request.EndAt >= fromStart);
        }
        if (filter.ToDate is { } to)
        {
            var toExclusive = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(x => x.request.StartAt < toExclusive);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim().ToLower();
            query = query.Where(x =>
                x.employee.FirstName.ToLower().Contains(search) ||
                x.employee.LastName.ToLower().Contains(search) ||
                x.employee.EmployeeNumber.ToLower().Contains(search));
        }

        var rows = await query.OrderByDescending(x => x.request.CreatedAt).ToListAsync(ct);
        return rows.Select(x => new LeavePendingApprovalListRow(
            x.request,
            LeaveEntitlementMapper.EmployeeName(x.employee.FirstName, x.employee.LastName),
            x.leaveType.Name,
            x.leaveType.Code)).ToList();
    }

    public async Task<IReadOnlyList<LeaveRequestAllListRow>> ListAllAsync(
        Guid tenantId,
        LeaveRequestAllListFilter filter,
        CancellationToken ct = default)
    {
        var query =
            from request in _db.LeaveRequests.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on request.EmployeeId equals employee.Id
            join leaveType in _db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            join department in _db.Departments.AsNoTracking() on employee.DepartmentId equals department.Id into departments
            from department in departments.DefaultIfEmpty()
            where request.TenantId == tenantId
            select new { request, employee, leaveType, department };

        if (filter.DepartmentId is { } departmentId)
            query = query.Where(x => x.employee.DepartmentId == departmentId);
        if (filter.LeaveTypeId is { } leaveTypeId)
            query = query.Where(x => x.request.LeaveTypeId == leaveTypeId);
        if (!string.IsNullOrWhiteSpace(filter.Status))
            query = query.Where(x => x.request.Status == filter.Status);
        if (filter.FromDate is { } from)
        {
            var fromStart = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(x => x.request.EndAt >= fromStart);
        }
        if (filter.ToDate is { } to)
        {
            var toExclusive = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(x => x.request.StartAt < toExclusive);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var search = filter.Search.Trim().ToLower();
            query = query.Where(x =>
                x.employee.FirstName.ToLower().Contains(search) ||
                x.employee.LastName.ToLower().Contains(search) ||
                x.employee.EmployeeNumber.ToLower().Contains(search));
        }

        var rows = await query.OrderByDescending(x => x.request.CreatedAt).ToListAsync(ct);
        var requestIds = rows.Select(x => x.request.Id).ToList();
        var approverRows = await (
            from approver in _db.LeaveRequestApprovers.AsNoTracking()
            join person in _db.Employees.AsNoTracking() on approver.ApproverEmployeeId equals person.Id
            where approver.TenantId == tenantId && requestIds.Contains(approver.LeaveRequestId)
            orderby approver.SequenceOrder
            select new { approver.LeaveRequestId, person.FirstName, person.LastName })
            .ToListAsync(ct);
        var approverNames = approverRows
            .GroupBy(a => a.LeaveRequestId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<string>)g.Select(a => LeaveEntitlementMapper.EmployeeName(a.FirstName, a.LastName)).Distinct().ToList());

        return rows.Select(x => new LeaveRequestAllListRow(
            x.request,
            LeaveEntitlementMapper.EmployeeName(x.employee.FirstName, x.employee.LastName),
            x.employee.DepartmentId,
            x.department?.Name,
            x.leaveType.Name,
            approverNames.TryGetValue(x.request.Id, out var names) ? names : [])).ToList();
    }

    public Task AddApproverAsync(LeaveRequestApprover approver, CancellationToken ct = default)
    {
        _db.LeaveRequestApprovers.Add(approver);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<LeaveApprovalHistoryRow>> ListApprovalHistoryAsync(
        Guid tenantId,
        Guid approverEmployeeId,
        DateOnly? fromDate,
        DateOnly? toDate,
        int limit,
        CancellationToken ct = default)
    {
        string[] acted =
        [
            LeaveRequestApproverStatuses.Approved,
            LeaveRequestApproverStatuses.Rejected
        ];

        var query =
            from approver in _db.LeaveRequestApprovers.AsNoTracking()
            join request in _db.LeaveRequests.AsNoTracking() on approver.LeaveRequestId equals request.Id
            join employee in _db.Employees.AsNoTracking() on request.EmployeeId equals employee.Id
            join leaveType in _db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            where approver.TenantId == tenantId &&
                  request.TenantId == tenantId &&
                  approver.ApproverEmployeeId == approverEmployeeId &&
                  (acted.Contains(approver.Status)
                   || (approver.Status == LeaveRequestApproverStatuses.Skipped
                       && request.Status != LeaveRequestStatuses.Pending
                       && (!_db.LeavePolicyVersions.Any(v => v.TenantId == tenantId && v.Id == request.LeavePolicyVersionId
                               && v.ApprovalMode == LeaveApprovalModes.InOrder)
                           // An ordered step they passed on: the person who took it sits at the same place in the order.
                           || _db.LeaveRequestApprovers.Any(other => other.TenantId == tenantId && other.LeaveRequestId == request.Id
                               && other.SequenceOrder == approver.SequenceOrder && other.Id != approver.Id))))
            select new
            {
                request,
                employee.FirstName,
                employee.LastName,
                LeaveTypeName = leaveType.Name,
                approver.Status,
                approver.Comment,
                ActedAt = approver.DecidedAt ?? request.UpdatedAt ?? request.CreatedAt
            };

        if (fromDate is { } from)
        {
            var fromStart = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(x => x.request.EndAt >= fromStart);
        }
        if (toDate is { } to)
        {
            var toExclusive = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            query = query.Where(x => x.request.StartAt < toExclusive);
        }

        var rows = await query.OrderByDescending(x => x.ActedAt).Take(limit).ToListAsync(ct);
        return rows.Select(x => new LeaveApprovalHistoryRow(
            x.request,
            LeaveEntitlementMapper.EmployeeName(x.FirstName, x.LastName),
            x.LeaveTypeName,
            x.Status,
            x.ActedAt,
            x.Comment)).ToList();
    }

    public Task AddBalanceAuditAsync(LeaveBalanceAudit audit, CancellationToken ct = default)
    {
        _db.LeaveBalanceAudits.Add(audit);
        return Task.CompletedTask;
    }

    public Task AddDocumentsAsync(IReadOnlyCollection<LeaveRequestDocument> documents, CancellationToken ct = default)
    {
        _db.LeaveRequestDocuments.AddRange(documents);
        return Task.CompletedTask;
    }

    public async Task<bool> AreAvailableFileRecordsAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> fileRecordIds,
        CancellationToken ct = default)
    {
        if (fileRecordIds.Count == 0)
            return true;

        var distinct = fileRecordIds.Distinct().ToArray();
        var available = await _db.FileRecords.AsNoTracking()
            .CountAsync(f => f.TenantId == tenantId
                && distinct.Contains(f.Id)
                && f.Status == FileRecordStatus.Available, ct);
        return available == distinct.Length;
    }

    public async Task<int> CountDocumentsAsync(Guid tenantId, Guid requestId, CancellationToken ct = default)
        => await _db.LeaveRequestDocuments.AsNoTracking().CountAsync(x => x.TenantId == tenantId && x.LeaveRequestId == requestId, ct);

    public async Task<IReadOnlyList<LeaveRequest>> ListSubmittedOnBehalfAsync(Guid tenantId, Guid submitterUserId, CancellationToken ct = default)
        => await _db.LeaveRequests.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.SubmittedOnBehalfOfBy == submitterUserId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, Guid>> ListCurrentApproversAsync(Guid tenantId, IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default)
    {
        if (requestIds.Count == 0)
            return new Dictionary<Guid, Guid>();
        var ids = requestIds.ToList();
        var rows = await _db.LeaveRequestApprovers.AsNoTracking()
            .Where(x => x.TenantId == tenantId && ids.Contains(x.LeaveRequestId) && x.Status == LeaveRequestApproverStatuses.Pending)
            .Select(x => new { x.LeaveRequestId, x.ApproverEmployeeId, x.SequenceOrder })
            .ToListAsync(ct);
        return rows.GroupBy(x => x.LeaveRequestId)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.SequenceOrder).ThenBy(x => x.ApproverEmployeeId).First().ApproverEmployeeId);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ListLeaveTypeNamesAsync(Guid tenantId, IReadOnlyCollection<Guid> leaveTypeIds, CancellationToken ct = default)
    {
        var ids = leaveTypeIds.ToList();
        return await _db.LeaveTypes.AsNoTracking().Where(x => x.TenantId == tenantId && ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
    }

    public void RemoveApprover(LeaveRequestApprover approver) => _db.LeaveRequestApprovers.Remove(approver);

    public async Task<IReadOnlyList<LeaveRequestDayAllocation>> ListActiveAllocationsAsync(Guid tenantId, Guid requestId, CancellationToken ct = default)
        => await _db.LeaveRequestDayAllocations
            .Where(x => x.TenantId == tenantId && x.LeaveRequestId == requestId && x.Status == LeaveRequestDayAllocationStatuses.Active)
            .OrderBy(x => x.LeaveDate)
            .ToListAsync(ct);

    public async Task AddAllocationsAsync(IReadOnlyCollection<LeaveRequestDayAllocation> allocations, CancellationToken ct = default)
        => await _db.LeaveRequestDayAllocations.AddRangeAsync(allocations, ct);

    public async Task<IReadOnlyList<LeaveBalanceAudit>> ListBalanceAuditsSinceAsync(
        Guid tenantId, Guid employeeId, Guid leaveTypeId, DateTimeOffset since, CancellationToken ct = default)
        => await _db.LeaveBalanceAudits.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.EmployeeId == employeeId && x.LeaveTypeId == leaveTypeId && x.CreatedAt > since)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
