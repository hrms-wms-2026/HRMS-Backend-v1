using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>
/// Settings → Reports → Attendance summary: one row per visible employee for an inclusive date range.
/// Search matches name or employee number; DepartmentId only narrows the viewer's own visibility.
/// </summary>
public sealed record GetAttendanceSummaryReportQuery(DateOnly From, DateOnly To, Guid? DepartmentId, string? Search)
    : IRequest<Result<AttendanceSummaryReportResponse>>;

/// <summary>
/// The same report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (AttendanceSummaryReportFileBuilder.Columns); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportAttendanceSummaryReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null)
    : IRequest<Result<ReportFile>>;

public sealed record AttendanceSummaryReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<AttendanceSummaryReportRow> Rows,
    IReadOnlyList<AttendanceSummaryReportDepartment> Departments,
    AttendanceSummaryReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// WorkingDays counts every expected working day in the range (holidays, days off and days outside employment
/// excluded). PresentDays includes LateDays. PendingDays are today's expected days with no clock-in yet; they count
/// as working days but neither present nor absent. AttendanceRate is present ÷ (present + absent), leave excluded.
/// NotRequiredDays are working days on which the work mode needed no clock-in; no other count includes them.
/// </summary>
public sealed record AttendanceSummaryReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string? Position,
    int WorkingDays,
    int PresentDays,
    int LateDays,
    int AbsentDays,
    int LeaveDays,
    int PendingDays,
    decimal? AttendanceRate,
    int NotRequiredDays = 0);

public sealed record AttendanceSummaryReportDepartment(Guid Id, string Name);

public sealed record AttendanceSummaryReportTotals(
    int Employees, int WorkingDays, int PresentDays, int LateDays, int AbsentDays, int LeaveDays, decimal? AttendanceRate);
