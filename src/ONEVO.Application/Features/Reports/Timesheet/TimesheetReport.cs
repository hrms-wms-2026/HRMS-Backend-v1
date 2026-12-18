using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.Timesheet;

/// <summary>
/// Settings → Reports → Timesheet: hours clocked on tasks, one row per employee, day and task, for an inclusive date
/// range. Search matches name, employee number, project or task; DepartmentId and ProjectId only narrow the viewer's
/// own visibility. Rows are capped at PreviewLimit for the page; Totals always cover every row.
/// </summary>
public sealed record GetTimesheetReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? ProjectId, string? Search, int? PreviewLimit = null)
    : IRequest<Result<TimesheetReportResponse>>;

/// <summary>
/// The full timesheet as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (TimesheetReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportTimesheetReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? ProjectId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null)
    : IRequest<Result<ReportFile>>;

public sealed record TimesheetReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<TimesheetReportRow> Rows,
    int TotalRows,
    IReadOnlyList<TimesheetReportOption> Departments,
    IReadOnlyList<TimesheetReportOption> Projects,
    TimesheetReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// Minutes clocked by one employee on one task on one local day (the employee's own timezone). A session that runs
/// past midnight is split across both days; a session still open counts up to now.
/// </summary>
public sealed record TimesheetReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    DateOnly Date,
    string? Project,
    string? TaskId,
    string Task,
    int Minutes,
    decimal Hours);

public sealed record TimesheetReportOption(Guid Id, string Name);

public sealed record TimesheetReportTotals(int Employees, int Tasks, int Minutes, decimal Hours);
