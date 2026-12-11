using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.WorkManagement.Tasks;

/// <summary>Assigned tasks for the Task delivery report. Task joins keep the default query filters, so meeting tasks
/// never appear; checklist tasks are left out explicitly.</summary>
public sealed class EfTaskDeliveryReadRepository(ApplicationDbContext db) : ITaskDeliveryReadRepository
{
    public async Task<IReadOnlyList<TaskDeliveryItem>> ListAssignedTasksAsync(
        Guid tenantId,
        IReadOnlyCollection<Guid> employeeIds,
        DateTimeOffset completedFrom,
        DateTimeOffset completedTo,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return [];

        var ids = employeeIds.Distinct().ToList();
        return await (
                from a in db.TaskAssignments.AsNoTracking()
                join t in db.WorkTasks.AsNoTracking() on a.TaskId equals t.Id
                join p in db.Projects.AsNoTracking() on t.ProjectId equals p.Id
                join st in db.TaskStatuses.AsNoTracking() on t.StatusId equals st.Id into statuses
                from st in statuses.DefaultIfEmpty()
                let complete = (st != null && st.MarksTaskComplete) || t.ProgressPercent >= 100
                where t.TenantId == tenantId
                    && !t.IsDeleted
                    && t.TaskKind == WorkTaskKinds.Standard
                    && ids.Contains(a.EmployeeId)
                    && (!complete || (t.CompletedAt >= completedFrom && t.CompletedAt <= completedTo))
                select new TaskDeliveryItem(
                    t.Id, t.ProjectId, p.Name, a.EmployeeId, complete, t.DueDate, t.CompletedAt, t.StoryPoints))
            .ToListAsync(ct);
    }
}
