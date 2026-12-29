using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.TimeAttendance.Alerts;

namespace ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;

/// <summary>
/// Attendance alerts report read model: alerts left-joined to their deduction, its leave type and the reviewer. The
/// tenant / soft-delete query filters apply to every table. An alert keeps one deduction; should two ever exist, the
/// newest wins.
/// </summary>
public sealed class EfAttendanceAlertReportReadRepository(ApplicationDbContext db) : IAttendanceAlertReportReadRepository
{
    public async Task<IReadOnlyList<AttendanceAlertReportItem>> ListAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid> employeeIds, DateOnly fromDate, DateOnly toDate,
        CancellationToken ct = default)
    {
        if (employeeIds.Count == 0)
            return [];
        var ids = employeeIds.Distinct().ToList();

        var rows = await (
            from alert in db.AttendanceAlerts.AsNoTracking()
            join deduction in db.AttendanceAlertDeductions.AsNoTracking() on alert.Id equals deduction.AlertId into deductions
            from deduction in deductions.DefaultIfEmpty()
            join leaveType in db.LeaveTypes.AsNoTracking() on deduction.LeaveTypeId equals leaveType.Id into leaveTypes
            from leaveType in leaveTypes.DefaultIfEmpty()
            join reviewer in db.Employees.AsNoTracking() on alert.ResolvedByEmployeeId equals reviewer.Id into reviewers
            from reviewer in reviewers.DefaultIfEmpty()
            where alert.TenantId == tenantId
                && ids.Contains(alert.EmployeeId)
                && (alert.LegalEntityId == null || alert.LegalEntityId == legalEntityId)
                && alert.WorkDate >= fromDate
                && alert.WorkDate <= toDate
            select new
            {
                alert.Id,
                alert.EmployeeId,
                alert.WorkDate,
                alert.SignalKey,
                alert.Severity,
                alert.Status,
                alert.Outcome,
                alert.Note,
                alert.DetailsJson,
                alert.DetectedAt,
                ReviewerFirst = reviewer == null ? null : reviewer.FirstName,
                ReviewerLast = reviewer == null ? null : reviewer.LastName,
                alert.ResolvedAt,
                DeductionCreatedAt = deduction == null ? (DateTimeOffset?)null : deduction.CreatedAt,
                DeductionHours = deduction == null ? (decimal?)null : deduction.Hours,
                DeductionStatus = deduction == null ? null : deduction.Status,
                LeaveType = leaveType == null ? null : leaveType.Name,
            })
            .ToListAsync(ct);

        return rows
            .GroupBy(r => r.Id)
            .Select(g => g.OrderByDescending(r => r.DeductionCreatedAt).First())
            .Select(r => new AttendanceAlertReportItem(
                r.Id, r.EmployeeId, r.WorkDate, r.SignalKey, r.Severity, r.Status, r.Outcome, r.Note, r.DetailsJson,
                r.DetectedAt,
                r.ReviewerFirst is null && r.ReviewerLast is null ? null : $"{r.ReviewerFirst} {r.ReviewerLast}".Trim(),
                r.ResolvedAt, r.DeductionHours, r.DeductionStatus, r.LeaveType))
            .ToList();
    }
}
