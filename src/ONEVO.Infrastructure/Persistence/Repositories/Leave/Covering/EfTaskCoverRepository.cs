using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Leave.Covering;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Covering;

public sealed class EfTaskCoverRepository(ApplicationDbContext db) : ITaskCoverRepository
{
    public async Task<IReadOnlyList<CoverableTask>> ListTasksDueAsync(
        Guid tenantId, Guid employeeId, DateOnly firstDay, DateOnly lastDay, CancellationToken ct = default)
        => await (
            from task in db.WorkTasks.AsNoTracking()
            join status in db.TaskStatuses.AsNoTracking() on task.StatusId equals status.Id
            join project in db.Projects.AsNoTracking() on task.ProjectId equals project.Id
            where task.TenantId == tenantId && task.TaskKind == WorkTaskKinds.Standard && project.IsActive
                  && task.DueDate >= firstDay && task.DueDate <= lastDay
                  && !status.MarksTaskComplete && task.ProgressPercent < 100
                  && db.TaskAssignments.Any(a => a.TaskId == task.Id && a.EmployeeId == employeeId)
            orderby task.DueDate, task.ShortId
            select new CoverableTask(task.Id, task.ShortId, task.Title, task.DueDate!.Value, project.Id, project.Name, project.LeadId)
        ).ToListAsync(ct);

    public async Task<TaskCoverRow?> GetAsync(Guid tenantId, Guid coverId, CancellationToken ct = default)
        => (await RowsAsync(db.LeaveTaskCovers.Where(c => c.TenantId == tenantId && c.Id == coverId), ct)).FirstOrDefault();

    public Task<IReadOnlyList<TaskCoverRow>> ListForRequestAsync(Guid tenantId, Guid requestId, CancellationToken ct = default)
        => RowsAsync(db.LeaveTaskCovers.Where(c => c.TenantId == tenantId && c.LeaveRequestId == requestId), ct);

    public Task<IReadOnlyList<TaskCoverRow>> ListOpenForPersonAsync(
        Guid tenantId, Guid employeeId, DateOnly from, DateOnly to, CancellationToken ct = default)
        => RowsAsync(db.LeaveTaskCovers.Where(c =>
            c.TenantId == tenantId && c.CoverEmployeeId == employeeId && c.FromDate <= to && c.ToDate >= from
            && (c.Status == LeaveTaskCoverStatuses.Pending || c.Status == LeaveTaskCoverStatuses.Accepted)
            && db.LeaveRequests.Any(r => r.Id == c.LeaveRequestId
                && (r.Status == LeaveRequestStatuses.Pending || r.Status == LeaveRequestStatuses.Approved
                    || (r.Status == LeaveRequestStatuses.Cancelled && r.PartialCancelEffectiveDate != null)))), ct);

    public Task<IReadOnlyList<TaskCoverRow>> ListAskedAsync(
        Guid tenantId, Guid employeeId, DateTimeOffset since, CancellationToken ct = default)
        => RowsAsync(db.LeaveTaskCovers.Where(c =>
            c.TenantId == tenantId && c.CoverEmployeeId == employeeId
            && (c.Status == LeaveTaskCoverStatuses.Pending || c.CreatedAt >= since)), ct);

    public Task<int> CountWaitingAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
        => db.LeaveTaskCovers.CountAsync(
            c => c.TenantId == tenantId && c.CoverEmployeeId == employeeId && c.Status == LeaveTaskCoverStatuses.Pending, ct);

    public async Task<IReadOnlySet<Guid>> ListAwayAsync(
        Guid tenantId, DateTimeOffset startAt, DateTimeOffset endAt, CancellationToken ct = default)
    {
        // Cut short: stored as cancelled, and away until the day before.
        var firstDay = DateOnly.FromDateTime(startAt.Date);
        return (await db.LeaveRequests.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.StartAt < endAt && r.EndAt > startAt
                && (r.Status == LeaveRequestStatuses.Approved
                    || (r.Status == LeaveRequestStatuses.Cancelled && r.PartialCancelEffectiveDate > firstDay)))
            .Select(r => r.EmployeeId).Distinct().ToListAsync(ct)).ToHashSet();
    }

    public async Task AddAsync(LeaveTaskCover cover, IReadOnlyCollection<Guid> taskIds, CancellationToken ct = default)
    {
        await db.LeaveTaskCovers.AddAsync(cover, ct);
        await db.LeaveTaskCoverTasks.AddRangeAsync(taskIds.Select(taskId => new LeaveTaskCoverTask
        {
            Id = Guid.NewGuid(), TenantId = cover.TenantId, LeaveTaskCoverId = cover.Id, TaskId = taskId,
        }), ct);
    }

    private async Task<IReadOnlyList<TaskCoverRow>> RowsAsync(IQueryable<LeaveTaskCover> covers, CancellationToken ct)
    {
        var rows = await (
            from cover in covers
            join request in db.LeaveRequests on cover.LeaveRequestId equals request.Id
            orderby cover.CreatedAt, cover.Id
            select new { Cover = cover, Request = request }
        ).ToListAsync(ct);
        if (rows.Count == 0)
            return [];

        var ids = rows.Select(r => r.Cover.Id).ToList();
        var tasks = await (
            from covered in db.LeaveTaskCoverTasks.AsNoTracking()
            join task in db.WorkTasks.AsNoTracking() on covered.TaskId equals task.Id
            join project in db.Projects.AsNoTracking() on task.ProjectId equals project.Id
            where ids.Contains(covered.LeaveTaskCoverId)
            orderby task.DueDate, task.ShortId
            select new
            {
                covered.LeaveTaskCoverId,
                Task = new CoverableTask(task.Id, task.ShortId, task.Title, task.DueDate ?? default, project.Id, project.Name, project.LeadId),
            }
        ).ToListAsync(ct);
        var byCover = tasks.ToLookup(t => t.LeaveTaskCoverId, t => t.Task);
        return rows.Select(r => new TaskCoverRow(r.Cover, r.Request, byCover[r.Cover.Id].ToList())).ToList();
    }
}
