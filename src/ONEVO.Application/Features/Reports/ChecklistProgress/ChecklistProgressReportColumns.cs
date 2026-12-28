using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.ChecklistProgress;

/// <summary>The onboarding &amp; offboarding progress columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class ChecklistProgressReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<ChecklistProgressReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("position", "Position", r => r.Position ?? string.Empty),
        new("checklist", "Checklist", r => r.Checklist),
        new("startDate", "Started", r => r.StartDate),
        new("lastWorkingDay", "Last working day", r => r.LastWorkingDay),
        new("tasks", "Tasks", r => r.Tasks),
        new("done", "Done", r => r.Done),
        new("skipped", "Skipped", r => r.Skipped),
        new("open", "Open", r => r.Open),
        new("overdue", "Overdue", r => r.Overdue),
        new("percentComplete", "% complete", r => r.PercentComplete),
        new("nextTask", "Next task", r => r.NextTask ?? string.Empty),
        new("nextDueDate", "Next due", r => r.NextDueDate),
        new("state", "State", r => r.State),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<ChecklistProgressReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        ChecklistProgressReportResponse report, IReadOnlyList<ReportColumn<ChecklistProgressReportRow>> columns)
    {
        var t = report.Totals;
        List<(string Label, object Value)> summary =
        [
            ("Report", "Onboarding & offboarding progress"),
            ("As of", report.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Onboarding", t.Onboarding),
            ("Offboarding", t.Offboarding),
            ("In progress", t.InProgress),
            ("Finished", t.Finished),
            ("Open tasks", t.OpenTasks),
            ("Overdue tasks", t.OverdueTasks),
            ("Note", report.OffboardingIncluded
                ? "% complete counts done and skipped (approved bypass) tasks. Overdue is open tasks due before today (UTC)."
                : "Onboarding for people in your scope only. Offboarding is shown to those who see the whole company or "
                    + "can offboard employees."),
        ];

        return ReportFileWriter.Xlsx("Checklist progress", report.Rows, columns, summary, FileBaseName(report));
    }

    public static ReportFile Csv(
        ChecklistProgressReportResponse report, IReadOnlyList<ReportColumn<ChecklistProgressReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(ChecklistProgressReportResponse report) =>
        $"checklist-progress-{report.AsOf:yyyy-MM-dd}";
}
