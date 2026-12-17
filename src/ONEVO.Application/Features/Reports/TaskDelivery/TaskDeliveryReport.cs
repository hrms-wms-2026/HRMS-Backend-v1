using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.TaskDelivery;

/// <summary>
/// Settings → Reports → Task delivery: one row per visible employee for an inclusive range of up to 92 days, with the
/// tasks they completed in the range (on time or late against the due date) and the tasks open and overdue now.
/// Show (TaskDeliveryShow keys) keeps only people with overdue tasks and/or late completions; empty means everyone.
/// </summary>
public sealed record GetTaskDeliveryReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? ProjectId, string? Search, IReadOnlyList<string>? Show = null)
    : IRequest<Result<TaskDeliveryReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (TaskDeliveryReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportTaskDeliveryReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, Guid? ProjectId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Show = null)
    : IRequest<Result<ReportFile>>;

public static class TaskDeliveryShow
{
    public const string Overdue = "overdue";
    public const string Late = "late";

    public static readonly IReadOnlyList<string> All = [Overdue, Late];
}

public sealed record TaskDeliveryReportResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<TaskDeliveryReportRow> Rows,
    IReadOnlyList<TaskDeliveryReportOption> Departments,
    IReadOnlyList<TaskDeliveryReportOption> Projects,
    TaskDeliveryReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One employee. Completed counts tasks finished in the range in the employee's own days; OnTime and Late only count
/// those with a due date, and OnTimePercent is OnTime ÷ (OnTime + Late). OpenTasks and OverdueNow are as of now,
/// whatever the range.
/// </summary>
public sealed record TaskDeliveryReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    int Completed,
    int OnTime,
    int Late,
    int NoDueDate,
    decimal? OnTimePercent,
    decimal? AverageDaysLate,
    int OpenTasks,
    int OverdueNow,
    int StoryPoints);

public sealed record TaskDeliveryReportTotals(
    int Employees,
    int Completed,
    int OnTime,
    int Late,
    int NoDueDate,
    decimal? OnTimePercent,
    decimal? AverageDaysLate,
    int OpenTasks,
    int OverdueNow,
    int StoryPoints);

public sealed record TaskDeliveryReportOption(Guid Id, string Name);
