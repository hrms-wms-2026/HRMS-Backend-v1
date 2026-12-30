using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.Storage.File.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Request;

public class EfLeaveRequestRepository : ILeaveRequestRepository
{
    private readonly ApplicationDbContext _db;
    private readonly IDateTimeProvider _clock;

    public EfLeaveRequestRepository(ApplicationDbContext db, IDateTimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<bool> HasOverlappingPendingOrApprovedRequestAsync(
        Guid tenantId,
        Guid employeeId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        CancellationToken ct = default)
    {
        return await _db.LeaveRequests.AsNoTracking().AnyAsync(
            request =>
                request.TenantId == tenantId &&
                request.EmployeeId == employeeId &&
                (request.Status == LeaveRequestStatuses.Pending ||
                 request.Status == LeaveRequestStatuses.Approved) &&
                request.StartAt < endAt &&
                request.EndAt > startAt,
            ct);
    }

    public async Task<bool> HasOverlappingPendingOrApprovedRequestExceptAsync(
        Guid tenantId,
        Guid employeeId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        Guid excludeRequestId,
        CancellationToken ct = default)
    {
        return await _db.LeaveRequests.AsNoTracking().AnyAsync(
            request =>
                request.TenantId == tenantId &&
                request.EmployeeId == employeeId &&
                request.Id != excludeRequestId &&
                (request.Status == LeaveRequestStatuses.Pending ||
                 request.Status == LeaveRequestStatuses.Approved) &&
                request.StartAt < endAt &&
                request.EndAt > startAt,
            ct);
    }

    public async Task<IReadOnlyList<LeaveRequestListRow>> ListOwnAsync(
        Guid tenantId,
        Guid employeeId,
        LeaveRequestListFilter filter,
        CancellationToken ct = default)
    {
        var query =
            from request in _db.LeaveRequests.AsNoTracking()
            join leaveType in _db.LeaveTypes.AsNoTracking() on request.LeaveTypeId equals leaveType.Id
            join approvedBy in _db.Employees.AsNoTracking() on request.ApprovedBy equals approvedBy.Id into approvedByJoin
            from approvedBy in approvedByJoin.DefaultIfEmpty()
            where request.TenantId == tenantId && request.EmployeeId == employeeId
            select new { request, leaveType, ApprovedByName = approvedBy == null ? null : (approvedBy.FirstName + " " + approvedBy.LastName).Trim() };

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
        if (filter.LeaveTypeId is { } leaveTypeId)
            query = query.Where(x => x.request.LeaveTypeId == leaveTypeId);
        if (filter.CreatedFrom is { } createdFrom)
            query = query.Where(x => x.request.CreatedAt >= createdFrom);
        if (filter.CreatedTo is { } createdTo)
            query = query.Where(x => x.request.CreatedAt < createdTo);

        var rows = await query
            .OrderByDescending(x => x.request.CreatedAt)
            .ToListAsync(ct);

        // Approval progress per request: one grouped query for the whole page, not one per row.
        var requestIds = rows.Select(x => x.request.Id).ToList();
        var progress = new Dictionary<Guid, (int Approved, int Total)>();
        if (requestIds.Count > 0)
        {
            var counts = await _db.LeaveRequestApprovers.AsNoTracking()
                .Where(a => a.TenantId == tenantId && requestIds.Contains(a.LeaveRequestId) &&
                    a.Status != LeaveRequestApproverStatuses.Skipped && a.Status != LeaveRequestApproverStatuses.Cancelled)
                .GroupBy(a => a.LeaveRequestId)
                .Select(g => new { RequestId = g.Key, Total = g.Count(), Approved = g.Count(a => a.Status == LeaveRequestApproverStatuses.Approved) })
                .ToListAsync(ct);
            foreach (var count in counts)
                progress[count.RequestId] = (count.Approved, count.Total);
        }

        // One approval is enough under "any one", so "0 of 3 approved" would be wrong: count that as a single step.
        var versionIds = rows
            .Where(x => x.request.Status == LeaveRequestStatuses.Pending && progress.GetValueOrDefault(x.request.Id).Total > 1)
            .Select(x => x.request.LeavePolicyVersionId).OfType<Guid>().Distinct().ToList();
        var anyOneVersions = versionIds.Count == 0
            ? new HashSet<Guid>()
            : (await _db.LeavePolicyVersions.AsNoTracking()
                .Where(v => v.TenantId == tenantId && versionIds.Contains(v.Id) && v.ApprovalMode == LeaveApprovalModes.AnyOne)
                .Select(v => v.Id)
                .ToListAsync(ct)).ToHashSet();

        return rows.Select(x =>
        {
            var (approved, total) = progress.GetValueOrDefault(x.request.Id);
            if (x.request.LeavePolicyVersionId is { } versionId && anyOneVersions.Contains(versionId))
                total = Math.Min(total, 1);
            return new LeaveRequestListRow(
                x.request,
                x.leaveType.Name,
                x.leaveType.Code,
                string.IsNullOrWhiteSpace(x.ApprovedByName) ? null : x.ApprovedByName,
                approved,
                total);
        }).ToList();
    }

    public async Task<IReadOnlyList<LeaveApprovalDelegateRow>> ListActiveDelegatesAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> approverEmployeeIds,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default)
    {
        if (approverEmployeeIds.Count == 0)
            return [];

        return await _db.LeaveApprovalDelegates.AsNoTracking()
            .Where(row =>
                row.TenantId == tenantId &&
                approverEmployeeIds.Contains(row.ApproverEmployeeId) &&
                row.StartDate <= endDate &&
                row.EndDate >= startDate)
            .Select(row => new LeaveApprovalDelegateRow(row.ApproverEmployeeId, row.DelegateEmployeeId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<LeaveApprovalDelegateListRow>> ListDelegatesForApproverAsync(
        Guid tenantId,
        Guid approverEmployeeId,
        CancellationToken ct = default)
    {
        var rows = await (
            from row in _db.LeaveApprovalDelegates.AsNoTracking()
            join person in _db.Employees.AsNoTracking() on row.DelegateEmployeeId equals person.Id
            where row.TenantId == tenantId && row.ApproverEmployeeId == approverEmployeeId
            orderby row.StartDate
            select new LeaveApprovalDelegateListRow(
                row.Id,
                row.DelegateEmployeeId,
                (person.FirstName + " " + person.LastName).Trim(),
                row.StartDate,
                row.EndDate)
        ).ToListAsync(ct);
        return rows;
    }

    public async Task AddDelegateAsync(LeaveApprovalDelegate entity, CancellationToken ct = default)
        => await _db.LeaveApprovalDelegates.AddAsync(entity, ct);

    public Task<LeaveApprovalDelegate?> GetTrackedDelegateAsync(
        Guid tenantId, Guid id, CancellationToken ct = default)
        => _db.LeaveApprovalDelegates.FirstOrDefaultAsync(row => row.TenantId == tenantId && row.Id == id, ct);

    public void RemoveDelegate(LeaveApprovalDelegate entity)
        => _db.LeaveApprovalDelegates.Remove(entity);

    public async Task<int> CountDistinctEmployeesPendingOrApprovedInRangeAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return 0;

        var startInclusive = new DateTimeOffset(startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        var endExclusive = new DateTimeOffset(endDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
        return await _db.LeaveRequests.AsNoTracking()
            .Where(request =>
                request.TenantId == tenantId &&
                employeeIds.Contains(request.EmployeeId) &&
                (request.Status == LeaveRequestStatuses.Pending ||
                 request.Status == LeaveRequestStatuses.Approved) &&
                request.StartAt < endExclusive &&
                request.EndAt > startInclusive)
            .Select(request => request.EmployeeId)
            .Distinct()
            .CountAsync(ct);
    }

    public async Task AddPendingRequestAsync(LeaveRequestWriteSet writeSet, CancellationToken ct = default)
    {
        // Set (not +=) the target so the mutation is idempotent if the retrying execution
        // strategy replays this unit of work.
        var targetPendingHours = writeSet.Entitlement.PendingHours + writeSet.Request.PaidHours;

        // EnableRetryOnFailure configured - EF Core forbids a user-initiated BeginTransactionAsync
        // under a retrying execution strategy unless it runs inside ExecuteAsync (same wrapping as
        // EfLeavePolicyRepository / EfLeaveEntitlementRepository).
        var executionStrategy = _db.Database.CreateExecutionStrategy();
        await executionStrategy.ExecuteAsync(async () =>
        {
            // Joins a transaction the caller already opened (e.g. an approver-created leave inside an Inbox action).
            await using var transaction = _db.Database.IsRelational()
                && _db.Database.CurrentTransaction is null
                ? await _db.Database.BeginTransactionAsync(ct)
                : null;

            var overlaps = await _db.LeaveRequests.AnyAsync(
                request =>
                    request.TenantId == writeSet.Request.TenantId &&
                    request.EmployeeId == writeSet.Request.EmployeeId &&
                    (request.Status == LeaveRequestStatuses.Pending ||
                     request.Status == LeaveRequestStatuses.Approved) &&
                    request.StartAt < writeSet.Request.EndAt &&
                    request.EndAt > writeSet.Request.StartAt,
                ct);
            if (overlaps)
                throw new InvalidOperationException(LeaveRequestMessages.Overlap);

            writeSet.Entitlement.PendingHours = targetPendingHours;
            writeSet.Entitlement.UpdatedAt = _clock.UtcNow;

            if (_db.Entry(writeSet.Entitlement).State == EntityState.Detached)
                await _db.LeaveEntitlements.AddAsync(writeSet.Entitlement, ct);

            await _db.LeaveRequests.AddAsync(writeSet.Request, ct);
            await _db.LeaveRequestApprovers.AddRangeAsync(writeSet.Approvers, ct);
            await _db.LeaveRequestDocuments.AddRangeAsync(writeSet.Documents, ct);
            await _db.LeaveRequestDayAllocations.AddRangeAsync(writeSet.DayAllocations, ct);
            await _db.SaveChangesAsync(ct);

            if (transaction is not null)
                await transaction.CommitAsync(ct);
        });
    }

    public async Task<bool> AreAvailableFileRecordsAsync(
        Guid tenantId,
        Guid uploadedByUserId,
        IReadOnlyCollection<Guid> fileRecordIds,
        CancellationToken ct = default)
    {
        if (fileRecordIds.Count == 0)
            return true;

        var distinct = fileRecordIds.Distinct().ToArray();
        var available = await _db.FileRecords.AsNoTracking()
            .CountAsync(f => f.TenantId == tenantId
                && distinct.Contains(f.Id)
                && f.UploadedByUserId == uploadedByUserId
                && f.DeletedAt == null
                && f.Status != FileRecordStatus.Quarantined
                && f.Status != FileRecordStatus.Deleted,
                ct);
        return available == distinct.Length;
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<Guid>>> ListApproverEmployeeIdsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> requestIds, CancellationToken ct = default)
    {
        if (requestIds.Count == 0)
            return new Dictionary<Guid, IReadOnlyList<Guid>>();
        var ids = requestIds.ToList();
        var rows = await _db.LeaveRequestApprovers.AsNoTracking()
            .Where(a => a.TenantId == tenantId && ids.Contains(a.LeaveRequestId))
            .Select(a => new { a.LeaveRequestId, a.ApproverEmployeeId })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.LeaveRequestId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)g.Select(r => r.ApproverEmployeeId).Distinct().ToList());
    }
}
