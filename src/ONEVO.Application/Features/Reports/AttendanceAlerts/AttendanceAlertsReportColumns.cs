using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.AttendanceAlerts;

/// <summary>The attendance alerts columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class AttendanceAlertsReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<AttendanceAlertsReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("workDate", "Work date", r => r.WorkDate),
        new("issue", "Issue", r => r.Issue),
        new("detail", "Detail", r => r.Detail ?? string.Empty),
        new("state", "State", r => r.State),
        new("resolvedBy", "Resolved by", r => r.ResolvedBy ?? string.Empty),
        new("resolvedOn", "Resolved", r => r.ResolvedOn ?? string.Empty),
        new("note", "Note", r => r.Note ?? string.Empty),
        new("deductedHours", "Time off deducted (h)", r => r.DeductedHours),
        new("deductionStatus", "Deduction", r => r.DeductionStatus ?? string.Empty),
        new("leaveType", "Deducted from", r => r.LeaveType ?? string.Empty),
        new("detectedOn", "Raised", r => r.DetectedOn),
        new("daysOpen", "Days open", r => r.DaysOpen),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<AttendanceAlertsReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        AttendanceAlertsReportResponse report, IReadOnlyList<ReportColumn<AttendanceAlertsReportRow>> columns)
    {
        var t = report.Totals;
        return ReportFileWriter.Xlsx("Attendance alerts", report.Rows, columns,
        [
            ("Report", "Attendance alerts"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Times", $"Local time in {report.Timezone}"),
            ("Alerts", t.Alerts),
            ("Open", t.Open),
            ("Excused", t.Excused),
            ("Confirmed", t.Confirmed),
            ("Converted to time off", t.ConvertedToLeave),
            ("Time off given back", t.TimeOffReturned),
            ("Kept as time off", t.TimeOffKept),
            ("Time off deducted (h)", t.DeductedHours),
            ("Note", "Time off deducted counts charged and pending deductions; refunded ones are left out."),
        ], FileBaseName(report));
    }

    public static ReportFile Csv(
        AttendanceAlertsReportResponse report, IReadOnlyList<ReportColumn<AttendanceAlertsReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(AttendanceAlertsReportResponse report) =>
        $"attendance-alerts-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
