using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.Timesheet;

/// <summary>The timesheet's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class TimesheetReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<TimesheetReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("date", "Date", r => r.Date),
        new("project", "Project", r => r.Project ?? string.Empty),
        new("taskId", "Task ID", r => r.TaskId ?? string.Empty),
        new("task", "Task", r => r.Task),
        new("hours", "Hours", r => r.Hours),
        new("minutes", "Minutes", r => r.Minutes),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<TimesheetReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(TimesheetReportResponse report, IReadOnlyList<ReportColumn<TimesheetReportRow>> columns) =>
        ReportFileWriter.Xlsx("Timesheet", report.Rows, columns,
        [
            ("Report", "Timesheet"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", report.Totals.Employees),
            ("Total hours", report.Totals.Hours),
            ("Days", "Each person's own timezone; sessions past midnight are split; open sessions count up to the export time."),
        ], FileBaseName(report));

    public static ReportFile Csv(TimesheetReportResponse report, IReadOnlyList<ReportColumn<TimesheetReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(TimesheetReportResponse report) =>
        $"timesheet-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
