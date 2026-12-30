using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>The overtime &amp; short hours report's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class OvertimeReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<OvertimeReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("requiredHours", "Required hours", r => r.RequiredHours),
        new("workedHours", "Worked hours", r => r.WorkedHours),
        new("overtimeHours", "Overtime hours", r => r.OvertimeHours),
        new("shortHours", "Short hours", r => r.ShortHours),
        new("netHours", "Net hours", r => r.NetHours),
        new("overtimeDays", "Overtime days", r => r.OvertimeDays),
        new("shortDays", "Short days", r => r.ShortDays),
        new("daysOffWorkedHours", "Weekend/holiday hours", r => r.DaysOffWorkedHours),
        new("absentDays", "Absent days", r => r.AbsentDays),
        new("leaveDays", "Time off days", r => r.LeaveDays),
        new("missingClockOutDays", "Days missing clock-out", r => r.MissingClockOutDays),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<OvertimeReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(OvertimeReportResponse report, IReadOnlyList<ReportColumn<OvertimeReportRow>> columns) =>
        ReportFileWriter.Xlsx("Overtime", report.Rows, columns,
        [
            ("Report", "Overtime & short hours"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", report.Totals.Employees),
            ("Overtime hours", report.Totals.OvertimeHours),
            ("Short hours", report.Totals.ShortHours),
            ("Note", "Each day is measured on its own: overtime is time worked over the day's requirement (all time "
                + "worked on a weekend or holiday), short hours are the shortfall on attended working days. Breaks are "
                + "not worked time. Absent and time off days are counted, not measured; days not yet finished or missing "
                + "a clock-out are left out of the hours."),
        ], FileBaseName(report));

    public static ReportFile Csv(OvertimeReportResponse report, IReadOnlyList<ReportColumn<OvertimeReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(OvertimeReportResponse report) =>
        $"overtime-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
