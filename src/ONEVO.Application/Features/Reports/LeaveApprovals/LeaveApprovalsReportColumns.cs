using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.LeaveApprovals;

/// <summary>The leave approvals columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class LeaveApprovalsReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<LeaveApprovalsReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("leaveType", "Time off type", r => r.LeaveType),
        new("startDate", "From", r => r.StartDate),
        new("endDate", "To", r => r.EndDate),
        new("hours", "Hours", r => r.Hours),
        new("submittedOn", "Submitted", r => r.SubmittedOn),
        new("status", "Status", r => r.Status),
        new("approvers", "Approvers", r => r.Approvers ?? string.Empty),
        new("decidedBy", "Decided by", r => r.DecidedBy ?? string.Empty),
        new("decidedOn", "Decided", r => r.DecidedOn ?? string.Empty),
        new("hoursToDecide", "Hours to decide", r => r.HoursToDecide),
        new("daysWaiting", "Days waiting", r => r.DaysWaiting),
        new("approvalRule", "Approval rule", r => r.ApprovalRule ?? string.Empty),
        new("delegates", "Delegates", r => r.Delegates ?? string.Empty),
        new("onBehalf", "Submitted for them", r => r.OnBehalf),
        new("submittedBy", "Submitted by", r => r.SubmittedBy),
        new("noticeMissed", "Notice missed", r => r.NoticeMissed),
        new("comment", "Comment", r => r.Comment ?? string.Empty),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<LeaveApprovalsReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        LeaveApprovalsReportResponse report, IReadOnlyList<ReportColumn<LeaveApprovalsReportRow>> columns)
    {
        var t = report.Totals;
        return ReportFileWriter.Xlsx("Time off approvals", report.Rows, columns,
        [
            ("Report", "Time off approvals"),
            ("Submitted from", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Submitted to", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Times", $"Local time in {report.Timezone}"),
            ("Requests", t.Requests),
            ("Pending", t.Pending),
            ("Approved", t.Approved),
            ("Rejected", t.Rejected),
            ("Cancelled", t.Cancelled),
            ("Average hours to decide", (object?)t.AverageHoursToDecide ?? string.Empty),
            ("Oldest waiting (days)", (object?)t.OldestWaitingDays ?? string.Empty),
            ("Note", "Hours to decide runs from submission to the final decision; auto-approved requests are left out "
                + "of the average. Partly cancelled requests count as approved."),
        ], FileBaseName(report));
    }

    public static ReportFile Csv(
        LeaveApprovalsReportResponse report, IReadOnlyList<ReportColumn<LeaveApprovalsReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(LeaveApprovalsReportResponse report) =>
        $"time-off-approvals-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
