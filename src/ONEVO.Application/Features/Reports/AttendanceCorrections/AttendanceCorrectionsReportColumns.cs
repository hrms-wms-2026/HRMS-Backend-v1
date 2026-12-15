using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.AttendanceCorrections;

/// <summary>The attendance corrections columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class AttendanceCorrectionsReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<AttendanceCorrectionsReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("workDate", "Work date", r => r.WorkDate),
        new("type", "Type", r => r.Type),
        new("originalIn", "Was in", r => r.OriginalIn ?? string.Empty),
        new("originalOut", "Was out", r => r.OriginalOut ?? string.Empty),
        new("originalBreakMinutes", "Was break (min)", r => r.OriginalBreakMinutes),
        new("requestedIn", "Asked in", r => r.RequestedIn ?? string.Empty),
        new("requestedOut", "Asked out", r => r.RequestedOut ?? string.Empty),
        new("requestedBreakMinutes", "Asked break (min)", r => r.RequestedBreakMinutes),
        new("approvedIn", "Approved in", r => r.ApprovedIn ?? string.Empty),
        new("approvedOut", "Approved out", r => r.ApprovedOut ?? string.Empty),
        new("approvedBreakMinutes", "Approved break (min)", r => r.ApprovedBreakMinutes),
        new("paidHoursChange", "Paid time change (h)", r => r.PaidHoursChange),
        new("paidMinutesChange", "Paid time change (min)", r => r.PaidMinutesChange),
        new("reason", "Reason", r => r.Reason),
        new("status", "Status", r => r.Status),
        new("autoApproved", "Auto-approved", r => r.AutoApproved),
        new("requestedBy", "Requested by", r => r.RequestedBy),
        new("onBehalf", "Asked by someone else", r => r.OnBehalf),
        new("submittedOn", "Submitted", r => r.SubmittedOn),
        new("reviewedBy", "Reviewed by", r => r.ReviewedBy ?? string.Empty),
        new("reviewedOn", "Reviewed", r => r.ReviewedOn ?? string.Empty),
        new("reviewComment", "Review comment", r => r.ReviewComment ?? string.Empty),
        new("daysWaiting", "Days waiting", r => r.DaysWaiting),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<AttendanceCorrectionsReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        AttendanceCorrectionsReportResponse report, IReadOnlyList<ReportColumn<AttendanceCorrectionsReportRow>> columns)
    {
        var t = report.Totals;
        return ReportFileWriter.Xlsx("Attendance corrections", report.Rows, columns,
        [
            ("Report", "Attendance corrections"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Times", $"Local time in {report.Timezone}"),
            ("Requests", t.Requests),
            ("Pending", t.Pending),
            ("Approved", t.Approved),
            ("Rejected", t.Rejected),
            ("Cancelled", t.Cancelled),
            ("Paid time change (h)", t.PaidHoursChange),
            ("Note", "Paid time change is worked time after the approved correction minus before it, approved requests only."),
        ], FileBaseName(report));
    }

    public static ReportFile Csv(
        AttendanceCorrectionsReportResponse report, IReadOnlyList<ReportColumn<AttendanceCorrectionsReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(AttendanceCorrectionsReportResponse report) =>
        $"attendance-corrections-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
