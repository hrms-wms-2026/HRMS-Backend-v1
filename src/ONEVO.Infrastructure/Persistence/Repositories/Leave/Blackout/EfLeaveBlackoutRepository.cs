using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Blackout.Entities;
using ONEVO.Domain.Features.Leave.Common;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Blackout;

public class EfLeaveBlackoutRepository : ILeaveBlackoutRepository
{
    private readonly ApplicationDbContext _db;

    public EfLeaveBlackoutRepository(ApplicationDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<LeaveBlackoutPeriod>> ListAsync(Guid tenantId, bool includeInactive, CancellationToken ct = default)
    {
        var query = _db.LeaveBlackoutPeriods.AsNoTracking().Where(b => b.TenantId == tenantId);
        if (!includeInactive)
            query = query.Where(b => b.IsActive);
        return await query.OrderBy(b => b.StartDate).ThenBy(b => b.Name).ToListAsync(ct);
    }

    public async Task<LeaveBlackoutPeriod?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default)
        => await _db.LeaveBlackoutPeriods.FirstOrDefaultAsync(b => b.TenantId == tenantId && b.Id == id, ct);

    public async Task<IReadOnlyList<LeaveBlackoutPeriod>> ListActiveOverlappingAsync(
        Guid tenantId, DateOnly start, DateOnly end, CancellationToken ct = default)
        => await _db.LeaveBlackoutPeriods.AsNoTracking()
            .Where(b => b.TenantId == tenantId && b.IsActive && b.StartDate <= end && b.EndDate >= start)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<LeaveBlackoutImpactRow>> ListOverlappingRequestsAsync(
        Guid tenantId, DateOnly start, DateOnly end, CancellationToken ct = default)
    {
        var fromUtc = new DateTimeOffset(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var toExclusive = new DateTimeOffset(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        return await (
            from r in _db.LeaveRequests.AsNoTracking()
            join e in _db.Employees.AsNoTracking() on r.EmployeeId equals e.Id
            join t in _db.LeaveTypes.AsNoTracking() on r.LeaveTypeId equals t.Id
            where r.TenantId == tenantId
                && (r.Status == LeaveRequestStatuses.Pending || r.Status == LeaveRequestStatuses.Approved)
                && r.StartAt < toExclusive
                && r.EndAt > fromUtc
            orderby r.StartAt
            select new LeaveBlackoutImpactRow(
                r.Id,
                e.Id,
                (e.FirstName + " " + e.LastName).Trim(),
                e.LegalEntityId,
                e.DepartmentId,
                t.Id,
                t.Name,
                r.StartAt,
                r.EndAt,
                r.Status))
            .ToListAsync(ct);
    }

    public Task AddAsync(LeaveBlackoutPeriod blackout, CancellationToken ct = default)
    {
        _db.LeaveBlackoutPeriods.Add(blackout);
        return Task.CompletedTask;
    }

    public Task<int> SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
