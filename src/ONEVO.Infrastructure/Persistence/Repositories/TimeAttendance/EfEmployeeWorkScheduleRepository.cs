using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Infrastructure.Persistence.SqlServer;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;

public sealed class EfEmployeeWorkScheduleRepository(ApplicationDbContext db) : IEmployeeWorkScheduleRepository
{
    public async Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeesAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)
        => await db.EmployeeWorkSchedules.AsNoTracking()
            .Where(x => x.TenantId == tenantId && employeeIds.Contains(x.EmployeeId) && x.EffectiveFrom <= upTo)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeeAsync(
        Guid tenantId, Guid employeeId, CancellationToken ct)
        => await db.EmployeeWorkSchedules.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.EmployeeId == employeeId)
            .OrderBy(x => x.EffectiveFrom)
            .ToListAsync(ct);

    public Task<EmployeeWorkSchedule?> GetByIdAsync(Guid tenantId, Guid employeeId, Guid id, CancellationToken ct)
        => db.EmployeeWorkSchedules.FirstOrDefaultAsync(
            x => x.TenantId == tenantId && x.EmployeeId == employeeId && x.Id == id, ct);

    public Task<bool> ExistsOnDateAsync(
        Guid tenantId, Guid employeeId, DateOnly date, Guid? exceptId, CancellationToken ct)
        => db.EmployeeWorkSchedules.AnyAsync(
            x => x.TenantId == tenantId && x.EmployeeId == employeeId && x.EffectiveFrom == date
                 && (exceptId == null || x.Id != exceptId), ct);

    public void Add(EmployeeWorkSchedule schedule) => db.EmployeeWorkSchedules.Add(schedule);

    public void Remove(EmployeeWorkSchedule schedule) => db.EmployeeWorkSchedules.Remove(schedule);

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            return await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            // Two requests raced past ExistsOnDateAsync for the same (tenant, employee, date).
            throw new UniqueConstraintConflictException(ex);
        }
    }
}
