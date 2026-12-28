using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.CoreHr;

/// <summary>
/// Onboarding &amp; offboarding progress read model. One select with left joins (checklist → work task → status, and the
/// offboarding record); each task's effective state is decided in memory, exactly as
/// EfOnboardingPersistenceRepositories.ListEffectiveByEmployeeAsync does for the Overview card.
/// </summary>
public sealed class EfChecklistProgressReadRepository(ApplicationDbContext db) : IChecklistProgressReadRepository
{
    public async Task<IReadOnlyList<ChecklistProgressTask>> ListAsync(
        Guid tenantId, Guid legalEntityId, CancellationToken ct = default)
    {
        var rows = await (
            from checklist in db.EmployeeChecklistTasks.AsNoTracking()
            join e in db.Employees.AsNoTracking() on checklist.EmployeeId equals e.Id
            join department in db.Departments.AsNoTracking() on e.DepartmentId equals department.Id into departments
            from department in departments.DefaultIfEmpty()
            join workTask in db.WorkTasks.AsNoTracking() on checklist.WorkTaskId equals workTask.Id into workTasks
            from workTask in workTasks.DefaultIfEmpty()
            join status in db.TaskStatuses.AsNoTracking() on workTask.StatusId equals status.Id into statuses
            from status in statuses.DefaultIfEmpty()
            join record in db.OffboardingRecords.AsNoTracking() on checklist.OffboardingRecordId equals record.Id into records
            from record in records.DefaultIfEmpty()
            where checklist.TenantId == tenantId
                && e.TenantId == tenantId
                && e.LegalEntityId == legalEntityId
                && !e.IsDeleted
                && (record == null || record.Status != OffboardingRecordStatuses.Cancelled)
            select new
            {
                checklist.EmployeeId,
                e.EmployeeNumber,
                e.FirstName,
                e.LastName,
                e.DepartmentId,
                Department = department == null ? null : department.Name,
                e.HireDate,
                checklist.LifecycleType,
                checklist.OffboardingRecordId,
                RecordCreatedAt = record == null ? (DateTimeOffset?)null : record.CreatedAt,
                LastWorkingDate = record == null ? (DateOnly?)null : record.LastWorkingDate,
                checklist.TaskTitle,
                checklist.Sequence,
                checklist.DueDate,
                ChecklistStatus = checklist.Status,
                HasWorkTask = workTask != null,
                WorkProgress = workTask == null ? 0 : workTask.ProgressPercent,
                MarksComplete = status != null && status.MarksTaskComplete,
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new ChecklistProgressTask(
                r.EmployeeId,
                r.EmployeeNumber,
                $"{r.FirstName} {r.LastName}".Trim(),
                r.DepartmentId,
                r.Department,
                r.HireDate,
                r.LifecycleType,
                r.OffboardingRecordId,
                r.RecordCreatedAt,
                r.LastWorkingDate,
                r.TaskTitle,
                r.Sequence,
                r.DueDate,
                r.HasWorkTask
                    ? r.MarksComplete || r.WorkProgress == 100
                    : r.ChecklistStatus == EmployeeChecklistTaskStatuses.Completed,
                r.ChecklistStatus == EmployeeChecklistTaskStatuses.Bypassed))
            .ToList();
    }
}
