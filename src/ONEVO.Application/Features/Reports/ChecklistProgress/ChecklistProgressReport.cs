using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.ChecklistProgress;

/// <summary>
/// Settings → Reports → Onboarding &amp; offboarding progress: one row per onboarding or offboarding checklist, as of
/// today. States (ChecklistProgressStates keys) keep rows in progress, with overdue tasks and/or finished; empty means
/// every row.
/// </summary>
public sealed record GetChecklistProgressReportQuery(
    Guid? DepartmentId, string? Search, IReadOnlyList<string>? States = null)
    : IRequest<Result<ChecklistProgressReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (ChecklistProgressReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportChecklistProgressReportQuery(
    Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? States = null)
    : IRequest<Result<ReportFile>>;

public static class ChecklistProgressStates
{
    public const string InProgress = "in_progress";
    public const string Overdue = "overdue";
    public const string Finished = "finished";

    public static readonly IReadOnlyList<string> All = [InProgress, Overdue, Finished];
}

public static class ChecklistKinds
{
    public const string Onboarding = "onboarding";
    public const string Offboarding = "offboarding";

    public static string Label(string kind) => kind == Offboarding ? "Offboarding" : "Onboarding";
}

/// <summary>
/// OffboardingIncluded says whether the viewer sees offboarding checklists (company-wide viewers and those who can
/// offboard employees, who also see every onboarding checklist in the legal entity). Without it the report holds the
/// onboarding checklists of people in the viewer's Employees-list scope only.
/// </summary>
public sealed record ChecklistProgressReportResponse(
    DateOnly AsOf,
    bool OffboardingIncluded,
    IReadOnlyList<ChecklistProgressReportRow> Rows,
    IReadOnlyList<ChecklistProgressReportOption> Departments,
    ChecklistProgressReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One checklist. StartDate is the hire date (onboarding) or the day offboarding started; LastWorkingDay is offboarding
/// only. Done and Skipped (approved bypasses) both count towards PercentComplete; Overdue is open tasks due before
/// today. NextTask is the open task due soonest.
/// </summary>
public sealed record ChecklistProgressReportRow(
    string Id,
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string? Position,
    string ChecklistKey,
    string Checklist,
    DateOnly StartDate,
    DateOnly? LastWorkingDay,
    int Tasks,
    int Done,
    int Skipped,
    int Open,
    int Overdue,
    decimal PercentComplete,
    string? NextTask,
    DateOnly? NextDueDate,
    string StateKey,
    string State);

public sealed record ChecklistProgressReportTotals(
    int Rows, int Onboarding, int Offboarding, int InProgress, int Finished, int OpenTasks, int OverdueTasks);

public sealed record ChecklistProgressReportOption(Guid Id, string Name);
