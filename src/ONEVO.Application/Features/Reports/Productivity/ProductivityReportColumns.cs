using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.Productivity;

/// <summary>The Productivity summary's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class ProductivityReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<ProductivityReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("daysWithData", "Days with data", r => r.DaysWithData),
        new("workedHours", "Worked hours", r => r.WorkedHours),
        new("activeHours", "Active hours", r => r.ActiveHours),
        new("idleHours", "Idle hours", r => r.IdleHours),
        new("meetingHours", "Meeting hours", r => r.MeetingHours),
        new("focusHours", "Focus hours", r => r.FocusHours),
        new("workAppHours", "Work app hours", r => r.WorkAppHours),
        new("personalAppHours", "Personal app hours", r => r.PersonalAppHours),
        new("unknownAppHours", "Unknown app hours", r => r.UnknownAppHours),
        new("activePercent", "Active %", r => r.ActivePercent),
        new("activityScore", "Activity score", r => r.ActivityScore),
        new("dataCoverage", "Data coverage %", r => r.DataCoverage),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<ProductivityReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(ProductivityReportResponse report, IReadOnlyList<ReportColumn<ProductivityReportRow>> columns) =>
        ReportFileWriter.Xlsx("Productivity", report.Rows, columns,
        [
            ("Report", "Productivity summary"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Counted up to", report.CountedTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "Nothing yet"),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", report.Totals.Employees),
            ("Active hours", report.Totals.ActiveHours),
            ("Active %", report.Totals.ActivePercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
            ("Note", "From the desktop agent's nightly daily summaries, so today is not included. Active % is active ÷ (active + idle) over the whole range; activity score and data coverage are averaged over days with data. Blank means no monitoring data."),
        ], FileBaseName(report));

    public static ReportFile Csv(ProductivityReportResponse report, IReadOnlyList<ReportColumn<ProductivityReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(ProductivityReportResponse report) =>
        $"productivity-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
