using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.MeetingAttendance;

/// <summary>The meeting attendance columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class MeetingAttendanceReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<MeetingAttendanceReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("date", "Date", r => r.Date),
        new("time", "Time", r => r.Time),
        new("meeting", "Meeting", r => r.Meeting),
        new("organizer", "Organizer", r => r.Organizer ?? string.Empty),
        new("outcome", "Outcome", r => r.Outcome),
        new("minutesAttended", "Minutes attended", r => r.MinutesAttended),
        new("attendedPercent", "Attended %", r => r.AttendedPercent),
        new("lateMinutes", "Joined late (min)", r => r.LateMinutes),
        new("leftEarlyMinutes", "Left early (min)", r => r.LeftEarlyMinutes),
        new("firstJoined", "First joined", r => r.FirstJoined ?? string.Empty),
        new("lastLeft", "Last left", r => r.LastLeft ?? string.Empty),
        new("scheduledMinutes", "Scheduled (min)", r => r.ScheduledMinutes),
        new("source", "Attendance source", r => r.Source),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<MeetingAttendanceReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        MeetingAttendanceReportResponse report, IReadOnlyList<ReportColumn<MeetingAttendanceReportRow>> columns)
    {
        var t = report.Totals;
        return ReportFileWriter.Xlsx("Meeting attendance", report.Rows, columns,
        [
            ("Report", "Meeting attendance"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Times", $"Local time in {report.Timezone}"),
            ("Rows", t.Rows),
            ("Meetings", t.Meetings),
            ("Joined", t.Joined),
            ("No join recorded", t.NoJoinRecorded),
            ("Unknown", t.Unknown),
            ("Not tracked", t.NotTracked),
            ("Average attended %", (object?)t.AverageAttendedPercent ?? string.Empty),
            ("Note", "Attendance comes from Teams or Zoom. Not tracked means the meeting has no online meeting link; "
                + "Unknown means it was not synced yet or the sync failed. Private meetings are hidden except your own."),
        ], FileBaseName(report));
    }

    public static ReportFile Csv(
        MeetingAttendanceReportResponse report, IReadOnlyList<ReportColumn<MeetingAttendanceReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(MeetingAttendanceReportResponse report) =>
        $"meeting-attendance-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
