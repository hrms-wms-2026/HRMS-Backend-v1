using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.WorkManagement.Sprints.RepositoryInterfaces;
using ONEVO.Domain.Features.WorkManagement.Sprints.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.WorkManagement;

/// <summary>Milestones of the employee's projects for the Milestone progress report. Task reads keep the default query
/// filters, so meeting tasks never appear; checklist tasks are left out explicitly. Four batched queries.</summary>
public sealed class EfMilestoneProgressReadRepository(ApplicationDbContext db) : IMilestoneProgressReadRepository
{
    public async Task<IReadOnlyList<MilestoneProgressItem>> ListForMemberAsync(
        Guid tenantId,
        Guid employeeId,
        DateOnly from,
        DateOnly to,
        CancellationToken ct = default)
    {
        if (to < from)
            return [];
        var (rangeStart, rangeEnd) = (from, to);

        var projectIds = db.ProjectMembers.AsNoTracking()
            .Where(pm => pm.TenantId == tenantId && pm.EmployeeId == employeeId && pm.IsActive)
            .Select(pm => pm.ProjectId);

        var sprints = await (
                from s in db.Sprints.AsNoTracking()
                join p in db.Projects.AsNoTracking() on s.ProjectId equals p.Id
                where s.TenantId == tenantId
                      && !s.IsDeleted
                      && p.IsActive
                      && projectIds.Contains(s.ProjectId)
                      && (s.StartDate == null
                          || (s.StartDate <= rangeEnd && (s.EndDate ?? s.StartDate) >= rangeStart))
                select new { Sprint = s, Project = p.Name })
            .ToListAsync(ct);
        if (sprints.Count == 0)
            return [];

        var sprintIds = sprints.Select(s => s.Sprint.Id).ToList();
        var tasks = (await (
                    from t in db.WorkTasks.AsNoTracking()
                    join st in db.TaskStatuses.AsNoTracking() on t.StatusId equals st.Id into statuses
                    from st in statuses.DefaultIfEmpty()
                    where t.TenantId == tenantId
                          && !t.IsDeleted
                          && t.TaskKind == WorkTaskKinds.Standard
                          && t.SprintId != null
                          && sprintIds.Contains(t.SprintId.Value)
                    select new
                    {
                        SprintId = t.SprintId!.Value,
                        Fact = new MilestoneTaskFact(
                            t.Id, (st != null && st.MarksTaskComplete) || t.ProgressPercent >= 100, t.DueDate),
                    })
                .ToListAsync(ct))
            .ToLookup(t => t.SprintId, t => t.Fact);

        var logs = (await db.SprintActivityLogs.AsNoTracking()
                .Where(l => l.TenantId == tenantId
                            && sprintIds.Contains(l.SprintId)
                            && (l.Action == SprintActivityActions.Created
                                || l.Action == SprintActivityActions.Started
                                || l.Action == SprintActivityActions.TasksAdded))
                .Select(l => new { l.SprintId, l.Action, l.EmployeeId, l.OccurredAt, l.DetailsJson })
                .ToListAsync(ct))
            .ToLookup(l => l.SprintId);

        return sprints.Select(row =>
            {
                var s = row.Sprint;
                var entries = logs[s.Id].ToList();
                return new MilestoneProgressItem(
                    s.Id,
                    s.ProjectId,
                    row.Project,
                    s.Name,
                    s.Goal,
                    s.Status,
                    s.StartDate,
                    s.EndDate,
                    s.CompletedAt,
                    s.AchievedAt,
                    entries.Where(l => l.Action == SprintActivityActions.Created)
                        .OrderBy(l => l.OccurredAt).Select(l => (Guid?)l.EmployeeId).FirstOrDefault(),
                    entries.Where(l => l.Action == SprintActivityActions.Started)
                        .OrderBy(l => l.OccurredAt).Select(l => (DateTimeOffset?)l.OccurredAt).FirstOrDefault(),
                    tasks[s.Id].ToList(),
                    entries.Where(l => l.Action == SprintActivityActions.TasksAdded)
                        .OrderBy(l => l.OccurredAt)
                        .Select(l => new MilestoneTasksAdded(l.OccurredAt, l.DetailsJson))
                        .ToList());
            })
            .ToList();
    }
}
