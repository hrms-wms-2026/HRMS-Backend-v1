using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.TaskDelivery;

/// <summary>The task delivery columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class TaskDeliveryReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<TaskDeliveryReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("completed", "Completed", r => r.Completed),
        new("onTime", "On time", r => r.OnTime),
        new("late", "Late", r => r.Late),
        new("noDueDate", "No due date", r => r.NoDueDate),
        new("onTimePercent", "On time %", r => r.OnTimePercent),
        new("averageDaysLate", "Avg days late", r => r.AverageDaysLate),
        new("openTasks", "Open now", r => r.OpenTasks),
        new("overdueNow", "Overdue now", r => r.OverdueNow),
        new("storyPoints", "Story points done", r => r.StoryPoints),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<TaskDeliveryReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        TaskDeliveryReportResponse report, IReadOnlyList<ReportColumn<TaskDeliveryReportRow>> columns)
    {
        var t = report.Totals;
        List<(string Label, object Value)> summary =
        [
            ("Report", "Task delivery"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", t.Employees),
            ("Completed", t.Completed),
            ("On time", t.OnTime),
            ("Late", t.Late),
            ("On time %", (object?)t.OnTimePercent ?? string.Empty),
            ("Open now", t.OpenTasks),
            ("Overdue now", t.OverdueNow),
            ("Note", "On time means finished on or before the due date, in the assignee's own day; tasks with no due "
                + "date are not in on time %. A task counts for whoever it is assigned to now."),
        ];

        return ReportFileWriter.Xlsx("Task delivery", report.Rows, columns, summary, FileBaseName(report));
    }

    public static ReportFile Csv(
        TaskDeliveryReportResponse report, IReadOnlyList<ReportColumn<TaskDeliveryReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(TaskDeliveryReportResponse report) =>
        $"task-delivery-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
