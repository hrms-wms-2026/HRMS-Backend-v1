using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>
/// Settings → Reports → Overtime &amp; short hours: one row per visible employee for an inclusive date range, comparing
/// the time worked with the time required. Each day is measured on its own, so an overtime day never cancels a short
/// day. Hours filters the rows to people with overtime and/or short hours (OvertimeReportHours keys); empty means
/// everyone.
/// </summary>
public sealed record GetOvertimeReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, IReadOnlyList<string>? Hours = null)
    : IRequest<Result<OvertimeReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (OvertimeReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportOvertimeReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Hours = null)
    : IRequest<Result<ReportFile>>;

/// <summary>Row filter keys: people with any overtime, people with any short hours.</summary>
public static class OvertimeReportHours
{
    public const string Overtime = "overtime";
    public const string Short = "short";

    public static readonly IReadOnlyList<string> All = [Overtime, Short];
}

public sealed record OvertimeReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<OvertimeReportRow> Rows,
    IReadOnlyList<AttendanceSummaryReportDepartment> Departments,
    OvertimeReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One employee over the range, in hours (2 decimals).
/// RequiredHours / WorkedHours / NetHours cover the measured days: working days the person attended and clocked out,
/// plus days off they worked. OvertimeHours is the sum of each measured day's time over what was required (all of
/// it on a day off); ShortHours the sum of each attended working day's shortfall. DaysOffWorkedHours is the part of
/// the overtime worked on weekends and holidays. Absent and leave days are counted, not measured; days still open
/// or with a missing clock-out are counted in MissingClockOutDays and left out of the hours.
/// </summary>
public sealed record OvertimeReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    decimal RequiredHours,
    decimal WorkedHours,
    decimal OvertimeHours,
    decimal ShortHours,
    decimal NetHours,
    int OvertimeDays,
    int ShortDays,
    decimal DaysOffWorkedHours,
    int AbsentDays,
    int LeaveDays,
    int MissingClockOutDays);

public sealed record OvertimeReportTotals(
    int Employees,
    decimal RequiredHours,
    decimal WorkedHours,
    decimal OvertimeHours,
    decimal ShortHours,
    decimal NetHours,
    int OvertimeDays,
    int ShortDays,
    decimal DaysOffWorkedHours,
    int AbsentDays,
    int LeaveDays,
    int MissingClockOutDays);
