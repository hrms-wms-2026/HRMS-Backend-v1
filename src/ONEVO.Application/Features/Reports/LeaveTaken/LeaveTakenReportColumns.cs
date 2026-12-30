using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.LeaveTaken;

/// <summary>The Leave taken report's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class LeaveTakenReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<LeaveTakenReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("leaveType", "Time off type", r => r.LeaveType),
        new("paid", "Paid", r => r.Paid),
        new("startDate", "From", r => r.StartDate),
        new("endDate", "To", r => r.EndDate),
        new("status", "Status", r => r.Status),
        new("days", "Days", r => r.Days),
        new("paidHours", "Paid hours", r => r.PaidHours),
        new("unpaidHours", "Unpaid hours", r => r.UnpaidHours),
        new("daysInRange", "Days in range", r => r.DaysInRange),
        new("paidHoursInRange", "Paid hours in range", r => r.PaidHoursInRange),
        new("unpaidHoursInRange", "Unpaid hours in range", r => r.UnpaidHoursInRange),
        new("reason", "Reason", r => r.Reason),
        new("submittedOn", "Submitted on", r => r.SubmittedOn),
        new("approvedBy", "Approved by", r => r.ApprovedBy),
        new("approvedOn", "Approved on", r => r.ApprovedOn),
        new("onBehalf", "Submitted for them", r => r.OnBehalf),
        new("noticeMissed", "Notice missed", r => r.NoticeMissed),
        new("overBalanceHours", "Over balance (hours)", r => r.OverBalanceHours),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<LeaveTakenReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(LeaveTakenReportResponse report, IReadOnlyList<ReportColumn<LeaveTakenReportRow>> columns) =>
        ReportFileWriter.Xlsx("Time off taken", report.Rows, columns,
        [
            ("Report", "Time off taken"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Requests", report.Totals.Requests),
            ("Days in range", report.Totals.DaysInRange),
            ("Paid hours in range", report.Totals.PaidHoursInRange),
            ("Unpaid hours in range", report.Totals.UnpaidHoursInRange),
            ("Note", "Days and hours are what is booked now (after partial cancels or date edits). \"In range\" counts only the days between From and To."),
        ], FileBaseName(report));

    public static ReportFile Csv(LeaveTakenReportResponse report, IReadOnlyList<ReportColumn<LeaveTakenReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(LeaveTakenReportResponse report) =>
        $"time-off-taken-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
