using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.ProjectHours;

/// <summary>The Project hours report's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class ProjectHoursReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<ProjectHoursReportRow>> All =
    [
        new("project", "Project", r => r.Project),
        new("taskId", "Task ID", r => r.TaskId),
        new("task", "Task", r => r.Task),
        new("sprint", "Sprint", r => r.Sprint ?? string.Empty),
        new("assignee", "Assignee", r => r.Assignee ?? string.Empty),
        new("status", "Status", r => r.Status ?? string.Empty),
        new("dueDate", "Due date", r => r.DueDate is DateOnly d ? d : string.Empty),
        new("completedOn", "Completed on", r => r.CompletedOn is DateOnly d ? d : string.Empty),
        new("estimatedHours", "Estimated hours", r => r.EstimatedHours is decimal h ? h : string.Empty),
        new("loggedHours", "Logged in range", r => r.LoggedHours),
        new("totalLoggedHours", "Total logged", r => r.TotalLoggedHours),
        new("remainingHours", "Hours left", r => r.RemainingHours is decimal h ? h : string.Empty),
        new("usedPercent", "% of estimate", r => r.UsedPercent is decimal p ? p : string.Empty),
        new("budget", "Budget", r => r.Budget),
    ];

    /// <summary>Always written, so every row says which task it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["taskId", "task"];

    public static IReadOnlyList<ReportColumn<ProjectHoursReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(ProjectHoursReportResponse report,
        IReadOnlyList<ReportColumn<ProjectHoursReportRow>> columns) =>
        ReportFileWriter.Xlsx("Project hours", report.Rows, columns,
        [
            ("Report", "Project hours"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Tasks", report.Totals.Tasks),
            ("Estimated hours", report.Totals.EstimatedHours),
            ("Logged in range", report.Totals.LoggedHours),
            ("Total logged", report.Totals.TotalLoggedHours),
            ("Over estimate", report.Totals.OverEstimate),
            ("No estimate", report.Totals.NoEstimate),
            ("About logged in range", "Time your visible people clocked on the task in these dates, in each person's timezone."),
            ("About total logged", "Time anyone ever clocked on the task; open sessions count up to the export time."),
        ], FileBaseName(report));

    public static ReportFile Csv(ProjectHoursReportResponse report,
        IReadOnlyList<ReportColumn<ProjectHoursReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(ProjectHoursReportResponse report) =>
        $"project-hours-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
