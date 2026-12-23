using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;

public sealed class EfClockInExemptionRepository(ApplicationDbContext db) : IClockInExemptionRepository
{
    public async Task<ClockInExemptionLookup> LoadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly from, DateOnly to, CancellationToken ct)
        => employeeIds.Count == 0
            ? ClockInExemptionLookup.Empty
            : new ClockInExemptionLookup(await db.ClockInExemptions.AsNoTracking()
                .Where(x => x.TenantId == tenantId && employeeIds.Contains(x.EmployeeId)
                    && x.StartsOn <= to && (x.EndsOn == null || x.EndsOn >= from))
                .ToListAsync(ct));

    public async Task<IReadOnlyDictionary<Guid, ClockInExemption>> GetLatestTrackedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct)
        => (await db.ClockInExemptions
                .Where(x => x.TenantId == tenantId && employeeIds.Contains(x.EmployeeId))
                .ToListAsync(ct))
            .GroupBy(x => x.EmployeeId)
            .ToDictionary(g => g.Key, g => g.MaxBy(x => x.StartsOn)!);

    public async Task<IReadOnlyList<Guid>> ListEmployeeIdsByWorkModeAsync(
        Guid tenantId, Guid workModeId, CancellationToken ct)
        => await db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.WorkModeId == workModeId)
            .Select(e => e.Id)
            .ToListAsync(ct);

    public void Add(ClockInExemption exemption) => db.ClockInExemptions.Add(exemption);

    public void Remove(ClockInExemption exemption) => db.ClockInExemptions.Remove(exemption);
}
