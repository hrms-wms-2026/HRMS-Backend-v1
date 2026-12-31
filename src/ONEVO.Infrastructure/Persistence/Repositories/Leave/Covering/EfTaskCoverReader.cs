using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Tasks.Services;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.Leave.Covering;

public sealed class EfTaskCoverReader(ApplicationDbContext db, IDateTimeProvider clock) : ITaskCoverReader
{
    public async Task<bool> IsCoveringAsync(Guid tenantId, Guid taskId, Guid employeeId, CancellationToken ct = default)
        => (await ReadAsync(tenantId, employeeId, taskId, ct)).Contains(taskId);

    public Task<IReadOnlySet<Guid>> ListCoveredTaskIdsAsync(Guid tenantId, Guid employeeId, CancellationToken ct = default)
        => ReadAsync(tenantId, employeeId, null, ct);

    private async Task<IReadOnlySet<Guid>> ReadAsync(Guid tenantId, Guid employeeId, Guid? taskId, CancellationToken ct)
    {
        var now = clock.UtcNow;
        // The company's local day can be one either side of the UTC day; the exact day is compared below.
        var utcToday = DateOnly.FromDateTime(now.UtcDateTime);
        var (earliest, latest) = (utcToday.AddDays(-1), utcToday.AddDays(1));

        var rows = await (
            from cover in db.LeaveTaskCovers.AsNoTracking()
            join covered in db.LeaveTaskCoverTasks.AsNoTracking() on cover.Id equals covered.LeaveTaskCoverId
            join request in db.LeaveRequests.AsNoTracking() on cover.LeaveRequestId equals request.Id
            join owner in db.Employees.AsNoTracking() on request.EmployeeId equals owner.Id
            join company in db.LegalEntities.AsNoTracking() on owner.LegalEntityId equals (Guid?)company.Id into companies
            from company in companies.DefaultIfEmpty()
            where cover.TenantId == tenantId && cover.CoverEmployeeId == employeeId
                  && cover.Status == LeaveTaskCoverStatuses.Accepted
                  && cover.FromDate <= latest && cover.ToDate >= earliest
                  && (taskId == null || covered.TaskId == taskId)
                  && (request.Status == LeaveRequestStatuses.Approved
                      || (request.Status == LeaveRequestStatuses.Cancelled && request.PartialCancelEffectiveDate != null))
                  && db.TaskAssignments.Any(a => a.TaskId == covered.TaskId && a.EmployeeId == request.EmployeeId)
            select new { covered.TaskId, cover.FromDate, cover.ToDate, Request = request, Timezone = company == null ? null : company.Timezone }
        ).ToListAsync(ct);

        var active = rows.Where(row =>
        {
            var zone = AttendancePeriodCalculator.ResolveTimezone(row.Timezone);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
            var firstDayAway = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(row.Request.StartAt, zone).DateTime);
            return today >= row.FromDate && today <= row.ToDate
                && today >= firstDayAway && today <= TimeOffPeriod.LastDay(row.Request, zone);
        }).Select(row => row.TaskId).ToHashSet();

        return active.Count > 0 && await IsAwayAsync(tenantId, employeeId, now, ct) ? new HashSet<Guid>() : active;
    }

    /// <summary>A cover person who is off now covers nothing: only those days are lost, the cover itself stays.</summary>
    private async Task<bool> IsAwayAsync(Guid tenantId, Guid employeeId, DateTimeOffset now, CancellationToken ct)
    {
        var own = await (
            from request in db.LeaveRequests.AsNoTracking()
            join person in db.Employees.AsNoTracking() on request.EmployeeId equals person.Id
            join company in db.LegalEntities.AsNoTracking() on person.LegalEntityId equals (Guid?)company.Id into companies
            from company in companies.DefaultIfEmpty()
            where request.TenantId == tenantId && request.EmployeeId == employeeId && request.StartAt <= now && request.EndAt > now
                  && (request.Status == LeaveRequestStatuses.Approved
                      || (request.Status == LeaveRequestStatuses.Cancelled && request.PartialCancelEffectiveDate != null))
            select new { Request = request, Timezone = company == null ? null : company.Timezone }
        ).ToListAsync(ct);
        return own.Any(row =>
        {
            var zone = AttendancePeriodCalculator.ResolveTimezone(row.Timezone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime) <= TimeOffPeriod.LastDay(row.Request, zone);
        });
    }
}
