using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.TimeAttendance.Reports;

/// <summary>The attendance summary's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class AttendanceSummaryReportFileBuilder
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<AttendanceSummaryReportRow>> Columns =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("position", "Position", r => r.Position ?? string.Empty),
        new("workingDays", "Total working days", r => r.WorkingDays),
        new("presentDays", "Present days", r => r.PresentDays),
        new("lateDays", "Late days", r => r.LateDays),
        new("absentDays", "Absent days", r => r.AbsentDays),
        new("leaveDays", "Time off days", r => r.LeaveDays),
        new("pendingDays", "Not yet recorded", r => r.PendingDays),
        new("notRequiredDays", "Clock-in not required", r => r.NotRequiredDays),
        new("attendanceRate", "Attendance %", r => r.AttendanceRate),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    /// <summary>The chosen columns (none = all), or null when a key is unknown.</summary>
    public static IReadOnlyList<ReportColumn<AttendanceSummaryReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(Columns, RequiredKeys, keys);

    public static ReportFile Xlsx(AttendanceSummaryReportResponse report) => Xlsx(report, Columns);

    public static ReportFile Xlsx(
        AttendanceSummaryReportResponse report, IReadOnlyList<ReportColumn<AttendanceSummaryReportRow>> columns) =>
        ReportFileWriter.Xlsx("Attendance summary", report.Rows, columns,
        [
            ("Report", "Attendance summary"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", report.Totals.Employees),
        ], FileBaseName(report));

    public static ReportFile Csv(AttendanceSummaryReportResponse report) => Csv(report, Columns);

    public static ReportFile Csv(
        AttendanceSummaryReportResponse report, IReadOnlyList<ReportColumn<AttendanceSummaryReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(AttendanceSummaryReportResponse report) =>
        $"attendance-summary-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
