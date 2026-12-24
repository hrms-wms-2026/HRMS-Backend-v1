using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Application.Features.Storage.File.Helpers;
using ONEVO.Application.Common.Constants;
using ONEVO.Domain.Features.Storage.EntityAssets.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;

public sealed class EfShiftRepository(ApplicationDbContext db) : IShiftRepository
{
    public async Task<IReadOnlyList<ShiftDefinition>> ListAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct)
    {
        var shifts = await db.Shifts.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.LegalEntityId == legalEntityId)
            .OrderBy(x => x.Name)
            .ToListAsync(ct);
        return await WithTimesAsync(tenantId, shifts, ct);
    }

    public async Task<Dictionary<Guid, ShiftDefinition>> ListDefinitionsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> shiftIds, CancellationToken ct)
    {
        var shifts = await db.Shifts.AsNoTracking()
            .Where(x => x.TenantId == tenantId && shiftIds.Contains(x.Id))
            .ToListAsync(ct);
        return (await WithTimesAsync(tenantId, shifts, ct)).ToDictionary(d => d.Shift.Id);
    }

    private async Task<List<ShiftDefinition>> WithTimesAsync(Guid tenantId, List<Shift> shifts, CancellationToken ct)
    {
        if (shifts.Count == 0)
            return [];
        var ids = shifts.Select(s => s.Id).ToList();
        var times = (await db.ShiftTimes.AsNoTracking()
                .Where(x => x.TenantId == tenantId && ids.Contains(x.ShiftId))
                .ToListAsync(ct))
            .ToLookup(t => t.ShiftId);
        return shifts.Select(s => new ShiftDefinition(s, times[s.Id])).ToList();
    }

    public async Task<IReadOnlyList<EmployeeShiftOverride>> ListOverridesAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)
        => await db.EmployeeShiftOverrides.AsNoTracking()
            .Where(x => x.TenantId == tenantId && employeeIds.Contains(x.EmployeeId) && x.StartsOn <= upTo)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ShiftPerson>> ListPeopleAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid>? employeeIds, CancellationToken ct)
    {
        var employees = db.Employees.AsNoTracking().Where(e =>
            e.TenantId == tenantId && e.LegalEntityId == legalEntityId
            && e.EmploymentStatusId != EmploymentStatusIds.Terminated
            && e.EmploymentStatusId != EmploymentStatusIds.Resigned);
        if (employeeIds is not null)
            employees = employees.Where(e => employeeIds.Contains(e.Id));

        var seats = db.PositionAssignments.AsNoTracking().Where(x =>
            x.TenantId == tenantId
            && x.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
            && x.AssignmentStatus == PositionAssignmentStatus.Active);
        var avatars = db.EntityAssets.AsNoTracking().Where(a =>
            a.TenantId == tenantId
            && a.OwnerType == EntityAssetOwnerTypes.Employee
            && a.AssetPurpose == UploadPurposeCatalog.EmployeeAvatar
            && a.IsPrimary);

        var rows = await (from e in employees
                          join d in db.Departments.AsNoTracking() on e.DepartmentId equals d.Id into departmentJoin
                          from d in departmentJoin.DefaultIfEmpty()
                          join s in seats on e.Id equals s.EmployeeId into seatJoin
                          from s in seatJoin.DefaultIfEmpty()
                          join a in avatars on e.Id equals a.OwnerId into avatarJoin
                          from a in avatarJoin.DefaultIfEmpty()
                          select new ShiftPerson(
                              e.Id, e.UserId, e.FirstName + " " + e.LastName, e.EmployeeNumber, e.DepartmentId,
                              d == null ? null : d.Name,
                              s == null ? (Guid?)null : s.PositionId,
                              a == null ? (Guid?)null : a.FileRecordId,
                              e.HireDate, e.TerminationDate)).ToListAsync(ct);

        return rows.DistinctBy(p => p.Id)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> ListEmployeesOnShiftsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> shiftIds, DateOnly from, CancellationToken ct)
    {
        var result = shiftIds.Distinct().ToDictionary(id => id, _ => new HashSet<Guid>());
        if (result.Count > 0)
        {
            var working = db.Employees.AsNoTracking()
                .Where(e => e.TenantId == tenantId
                    && e.EmploymentStatusId != EmploymentStatusIds.Terminated
                    && e.EmploymentStatusId != EmploymentStatusIds.Resigned)
                .Select(e => e.Id);

            // A regular row counts while it is the newest started one, or still to come.
            var regular = await db.EmployeeWorkSchedules.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.ShiftId != null && shiftIds.Contains(x.ShiftId.Value)
                    && working.Contains(x.EmployeeId)
                    && !db.EmployeeWorkSchedules.Any(later => later.TenantId == tenantId
                        && later.EmployeeId == x.EmployeeId
                        && later.EffectiveFrom > x.EffectiveFrom && later.EffectiveFrom <= from))
                .Select(x => new { ShiftId = x.ShiftId!.Value, x.EmployeeId })
                .ToListAsync(ct);
            var dated = await db.EmployeeShiftOverrides.AsNoTracking()
                .Where(x => x.TenantId == tenantId && x.ShiftId != null && shiftIds.Contains(x.ShiftId.Value)
                    && working.Contains(x.EmployeeId) && x.EndsOn >= from)
                .Select(x => new { ShiftId = x.ShiftId!.Value, x.EmployeeId })
                .ToListAsync(ct);
            foreach (var row in regular.Concat(dated))
                result[row.ShiftId].Add(row.EmployeeId);
        }
        return result.ToDictionary(p => p.Key, p => (IReadOnlySet<Guid>)p.Value);
    }

    public async Task<bool> IsOnShiftAsync(Guid tenantId, Guid employeeId, DateOnly from, CancellationToken ct)
        => await db.EmployeeShiftOverrides.AnyAsync(
               x => x.TenantId == tenantId && x.EmployeeId == employeeId && x.EndsOn >= from, ct)
           || await db.EmployeeWorkSchedules.AnyAsync(
               x => x.TenantId == tenantId && x.EmployeeId == employeeId && x.ShiftId != null
                    && !db.EmployeeWorkSchedules.Any(later => later.TenantId == tenantId && later.EmployeeId == employeeId
                        && later.EffectiveFrom > x.EffectiveFrom && later.EffectiveFrom <= from), ct);

    public async Task<IReadOnlyList<ShiftHistoryRow>> ListChangesAsync(
        Guid tenantId, Guid employeeId, int take, CancellationToken ct)
    {
        var changes = await db.ShiftAssignmentChanges.AsNoTracking()
            .Where(x => x.TenantId == tenantId && x.EmployeeId == employeeId)
            .OrderByDescending(x => x.ChangedAt).ThenByDescending(x => x.StartsOn)
            .Take(take)
            .ToListAsync(ct);
        var userIds = changes.Select(c => c.ChangedByUserId).Distinct().ToList();
        var names = (await db.Employees.AsNoTracking()
                .Where(e => e.TenantId == tenantId && userIds.Contains(e.UserId))
                .Select(e => new { e.UserId, Name = e.FirstName + " " + e.LastName })
                .ToListAsync(ct))
            .GroupBy(e => e.UserId)
            .ToDictionary(g => g.Key, g => g.First().Name);
        return changes.Select(c => new ShiftHistoryRow(c, names.GetValueOrDefault(c.ChangedByUserId, "HR admin"))).ToList();
    }

    public async Task LockAsync(Guid legalEntityId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException($"{nameof(LockAsync)} must run inside a transaction.");
        if (!await SqlAppLock.TryAcquireAsync(db, $"shift-schedule:{legalEntityId:N}", 15_000, ct))
            throw new ConcurrencyConflictException(new TimeoutException("Another shift change of this company was still being saved."));
    }

    public void Add(Shift shift) => db.Shifts.Add(shift);
    public void Update(Shift shift) => db.Shifts.Update(shift);
    public void Add(ShiftTime time) => db.ShiftTimes.Add(time);
    public void Update(ShiftTime time) => db.ShiftTimes.Update(time);
    public void Remove(ShiftTime time) => db.ShiftTimes.Remove(time);
    public void Add(EmployeeWorkSchedule version) => db.EmployeeWorkSchedules.Add(version);
    public void Update(EmployeeWorkSchedule version) => db.EmployeeWorkSchedules.Update(version);
    public void Remove(EmployeeWorkSchedule version) => db.EmployeeWorkSchedules.Remove(version);
    public void Add(EmployeeShiftOverride shiftOverride) => db.EmployeeShiftOverrides.Add(shiftOverride);
    public void Update(EmployeeShiftOverride shiftOverride) => db.EmployeeShiftOverrides.Update(shiftOverride);
    public void Remove(EmployeeShiftOverride shiftOverride) => db.EmployeeShiftOverrides.Remove(shiftOverride);
    public void Add(ShiftAssignmentChange change) => db.ShiftAssignmentChanges.Add(change);

    public async Task<int> SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            return await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlServerErrors.IsUniqueViolation(ex))
        {
            throw new UniqueConstraintConflictException(ex);
        }
    }
}
