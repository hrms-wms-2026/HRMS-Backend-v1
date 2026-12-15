namespace ONEVO.Application.Features.TimeAttendance.Alerts;

/// <summary>
/// The Settings → Reports → Attendance alerts read: every live alert (open and resolved) of the given employees whose work
/// date is in [from, to], in one legal entity, with its leave deduction, the deduction's leave type and the reviewer's
/// name. One query.
/// </summary>
public interface IAttendanceAlertReportReadRepository
{
    Task<IReadOnlyList<AttendanceAlertReportItem>> ListAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid> employeeIds, DateOnly fromDate, DateOnly toDate,
        CancellationToken ct = default);
}

/// <summary>Deduction* is null when the alert never charged leave. ResolvedBy is the reviewer's name.</summary>
public sealed record AttendanceAlertReportItem(
    Guid Id,
    Guid EmployeeId,
    DateOnly WorkDate,
    string SignalKey,
    string Severity,
    string Status,
    string? Outcome,
    string? Note,
    string? DetailsJson,
    DateTimeOffset DetectedAt,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAt,
    decimal? DeductionHours,
    string? DeductionStatus,
    string? DeductionLeaveType);
