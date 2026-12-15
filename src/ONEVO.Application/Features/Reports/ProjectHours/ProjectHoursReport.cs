using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.ProjectHours;

/// <summary>
/// Settings → Reports → Project hours: every task that people the viewer may see clocked time on between From and To
/// (inclusive, max 92 days), with its estimate, the time logged in the range by those people and the time logged on it
/// by anyone, ever. DepartmentId narrows whose time counts; ProjectId narrows the tasks; Budget (over, within, none)
/// keeps tasks over their estimate, within it, or with no estimate. Search matches project, task, task ID or assignee.
/// </summary>
public sealed record GetProjectHoursReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? ProjectId, string? Search,
    IReadOnlyList<string>? Budget = null)
    : IRequest<Result<ProjectHoursReportResponse>>;

/// <summary>The report as a file: Format "xlsx" (default) or "csv"; Columns are row property names
/// (ProjectHoursReportColumns.All), empty means every column, and taskId + task are always kept.</summary>
public sealed record ExportProjectHoursReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? ProjectId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Budget = null)
    : IRequest<Result<ReportFile>>;

/// <summary>Budget buckets: over = logged more than estimated; within = logged no more than estimated; none = no estimate
/// (missing or zero).</summary>
public static class ProjectHoursBudgets
{
    public const string Over = "over";
    public const string Within = "within";
    public const string None = "none";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Over, Within, None };

    public static string Label(string key) => key switch
    {
        Over => "Over estimate",
        Within => "Within estimate",
        _ => "No estimate",
    };
}

public sealed record ProjectHoursReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<ProjectHoursReportRow> Rows,
    IReadOnlyList<ProjectHoursReportOption> Departments,
    IReadOnlyList<ProjectHoursReportOption> Projects,
    ProjectHoursReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One task. LoggedHours = time the viewer's people clocked on it in the range; TotalLoggedHours = time anyone ever
/// clocked on it (open sessions count up to now), the figure compared with the estimate. RemainingHours and UsedPercent
/// are null without an estimate; RemainingHours never goes below zero. Assignee is the assignee's name when the viewer
/// may see them, "Not in your view" otherwise, and null when the task is unassigned. CompletedOn is the UTC date the task was completed.
/// </summary>
public sealed record ProjectHoursReportRow(
    Guid Id,
    string Project,
    string TaskId,
    string Task,
    string? Sprint,
    string? Assignee,
    string? Status,
    DateOnly? DueDate,
    DateOnly? CompletedOn,
    decimal? EstimatedHours,
    decimal LoggedHours,
    decimal TotalLoggedHours,
    decimal? RemainingHours,
    decimal? UsedPercent,
    string BudgetKey,
    string Budget);

public sealed record ProjectHoursReportOption(Guid Id, string Name);

/// <summary>EstimatedHours sums the tasks that have an estimate.</summary>
public sealed record ProjectHoursReportTotals(
    int Tasks,
    decimal EstimatedHours,
    decimal LoggedHours,
    decimal TotalLoggedHours,
    int OverEstimate,
    int WithinEstimate,
    int NoEstimate);
