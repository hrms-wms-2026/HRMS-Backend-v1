using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.CoreHr;

/// <summary>
/// Joiners &amp; leavers read model. Kept to plain filtered selects (no group-by-first) so every query translates on
/// SQL Server; the latest assignment and offboarding record per employee are picked in memory.
/// </summary>
public sealed class EfEmployeeMovementReadRepository(ApplicationDbContext db) : IEmployeeMovementReadRepository
{
    public async Task<IReadOnlyList<EmployeeMovementRecord>> ListAsync(
        Guid tenantId, Guid legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var employees = await (
            from e in db.Employees.AsNoTracking()
            join department in db.Departments.AsNoTracking() on e.DepartmentId equals department.Id into departmentJoin
            from department in departmentJoin.DefaultIfEmpty()
            join type in db.EmploymentTypes.AsNoTracking() on e.EmploymentTypeId equals type.Id into typeJoin
            from type in typeJoin.DefaultIfEmpty()
            where e.TenantId == tenantId
                && e.LegalEntityId == legalEntityId
                && !e.IsDeleted
                && e.HireDate <= to
                && (e.TerminationDate == null || e.TerminationDate >= @from)
            select new
            {
                e.Id,
                e.EmployeeNumber,
                e.FirstName,
                e.LastName,
                e.DepartmentId,
                Department = department == null ? null : department.Name,
                EmploymentType = type == null ? null : type.Label,
                e.EmploymentStatusId,
                e.HireDate,
                e.TerminationDate,
            }).ToListAsync(ct);

        if (employees.Count == 0)
            return [];

        var ids = employees.Select(e => e.Id).ToList();

        var positions = (await (
                from assignment in db.PositionAssignments.AsNoTracking()
                join position in db.Positions.AsNoTracking() on assignment.PositionId equals position.Id
                where assignment.TenantId == tenantId
                    && assignment.AssignmentKind == PositionAssignmentKind.PrimaryEmployment
                    && ids.Contains(assignment.EmployeeId)
                select new { assignment.EmployeeId, assignment.EffectiveFrom, assignment.AssignmentStatus, position.Name })
                .ToListAsync(ct))
            .GroupBy(a => a.EmployeeId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(a => a.AssignmentStatus == PositionAssignmentStatus.Active)
                    .ThenByDescending(a => a.EffectiveFrom)
                    .First().Name);

        var offboarding = (await db.OffboardingRecords.AsNoTracking()
                .Where(r => r.TenantId == tenantId && ids.Contains(r.EmployeeId))
                .Select(r => new { r.EmployeeId, r.Status, r.Reason, r.LastWorkingDate, r.RehireEligibility, r.CreatedAt })
                .ToListAsync(ct))
            .GroupBy(r => r.EmployeeId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.CreatedAt).First());

        return employees
            .Select(e =>
            {
                var record = offboarding.GetValueOrDefault(e.Id);
                return new EmployeeMovementRecord(
                    e.Id,
                    e.EmployeeNumber,
                    $"{e.FirstName} {e.LastName}".Trim(),
                    e.DepartmentId,
                    e.Department,
                    positions.GetValueOrDefault(e.Id),
                    e.EmploymentType,
                    e.EmploymentStatusId,
                    e.HireDate,
                    e.TerminationDate,
                    record is null
                        ? null
                        : new EmployeeMovementOffboarding(
                            record.Status, record.Reason, record.LastWorkingDate, record.RehireEligibility));
            })
            .ToList();
    }
}
