using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;

namespace ONEVO.Infrastructure.Persistence.Repositories.WorkManagement.Tasks;

/// <summary>Task details and all-time clocking sessions for the Project hours report. Task joins keep the default query
/// filters, so meeting tasks never appear.</summary>
public sealed class EfTaskHoursReadRepository(ApplicationDbContext db) : ITaskHoursReadRepository
{
    public async Task<IReadOnlyDictionary<Guid, TaskHoursDetail>> GetTasksAsync(Guid tenantId,
        IReadOnlyCollection<Guid> taskIds, CancellationToken ct = default)
    {
        if (taskIds.Count == 0)
            return new Dictionary<Guid, TaskHoursDetail>();

        var tasks = await (
            from t in db.WorkTasks.AsNoTracking()
            join p in db.Projects.AsNoTracking() on t.ProjectId equals p.Id
            join st in db.TaskStatuses.AsNoTracking() on t.StatusId equals st.Id into statuses
            from st in statuses.DefaultIfEmpty()
            join sp in db.Sprints.AsNoTracking() on t.SprintId equals sp.Id into sprints
            from sp in sprints.DefaultIfEmpty()
            where t.TenantId == tenantId && !t.IsDeleted && taskIds.Contains(t.Id)
            select new
            {
                t.Id, t.ShortId, t.Title, t.ProjectId, Project = p.Name,
                Sprint = sp == null || sp.IsDeleted ? null : sp.Name,
                Status = st == null ? null : st.Name,
                MarksComplete = st != null && st.MarksTaskComplete,
                t.ProgressPercent, t.DueDate, t.CompletedAt, t.EstimatedHours,
            })
            .ToListAsync(ct);

        var assignees = (await (
                from a in db.TaskAssignments.AsNoTracking()
                join t in db.WorkTasks.AsNoTracking() on a.TaskId equals t.Id
                where t.TenantId == tenantId && !t.IsDeleted && taskIds.Contains(a.TaskId)
                select new { a.TaskId, a.EmployeeId })
                .ToListAsync(ct))
            .GroupBy(a => a.TaskId)
            .ToDictionary(g => g.Key, g => g.First().EmployeeId);

        return tasks.ToDictionary(t => t.Id, t => new TaskHoursDetail(
            t.Id, t.ShortId, t.Title, t.ProjectId, t.Project, t.Sprint, t.Status,
            t.MarksComplete || t.ProgressPercent >= 100, t.DueDate, t.CompletedAt, t.EstimatedHours,
            assignees.TryGetValue(t.Id, out var assignee) ? assignee : null));
    }

    public async Task<IReadOnlyList<TaskHoursSession>> ListSessionsForTasksAsync(Guid tenantId,
        IReadOnlyCollection<Guid> taskIds, CancellationToken ct = default)
    {
        if (taskIds.Count == 0)
            return [];
        return await db.TaskClockingSessions.AsNoTracking()
            .Where(s => s.TenantId == tenantId && !s.IsDeleted && taskIds.Contains(s.TaskId))
            .Select(s => new TaskHoursSession(s.TaskId, s.ClockInAt, s.ClockOutAt))
            .ToListAsync(ct);
    }
}
