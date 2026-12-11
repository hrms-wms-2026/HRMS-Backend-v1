using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>The daily register's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class DailyRegisterReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<DailyRegisterReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("date", "Date", r => r.Date),
        new("dayType", "Day type", r => r.DayType),
        new("status", "Status", r => r.Status),
        new("scheduledIn", "Scheduled in", r => r.ScheduledIn),
        new("scheduledOut", "Scheduled out", r => r.ScheduledOut),
        new("clockIn", "Clock in", r => r.ClockIn),
        new("clockOut", "Clock out", r => r.ClockOut),
        new("workedHours", "Worked hours", r => r.WorkedHours),
        new("breakMinutes", "Break (min)", r => r.BreakMinutes),
        new("lateMinutes", "Late (min)", r => r.LateMinutes),
        new("leftEarlyMinutes", "Left early (min)", r => r.LeftEarlyMinutes),
        new("workMode", "Work mode", r => r.WorkMode),
        new("clockedInFrom", "Clocked in from", r => r.ClockedInFrom),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<DailyRegisterReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(DailyRegisterReportResponse report, IReadOnlyList<ReportColumn<DailyRegisterReportRow>> columns) =>
        ReportFileWriter.Xlsx("Daily register", report.Rows, columns,
        [
            ("Report", "Daily attendance register"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", report.Totals.Employees),
            ("Rows", report.Totals.Days),
            ("Times", "Each day's schedule timezone."),
        ], FileBaseName(report));

    public static ReportFile Csv(DailyRegisterReportResponse report, IReadOnlyList<ReportColumn<DailyRegisterReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(DailyRegisterReportResponse report) =>
        $"daily-register-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
