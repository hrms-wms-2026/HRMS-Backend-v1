using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.JoinersLeavers;

/// <summary>The joiners &amp; leavers columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class JoinersLeaversReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<JoinersLeaversReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("position", "Position", r => r.Position ?? string.Empty),
        new("employmentType", "Employment type", r => r.EmploymentType ?? string.Empty),
        new("movement", "Movement", r => r.Movement),
        new("date", "Date", r => r.Date),
        new("status", "Status", r => r.Status),
        new("reason", "Reason", r => r.Reason ?? string.Empty),
        new("rehireEligible", "Rehire eligible", r => r.RehireEligible ?? string.Empty),
        new("tenureYears", "Tenure (years)", r => r.TenureYears),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<JoinersLeaversReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        JoinersLeaversReportResponse report, IReadOnlyList<ReportColumn<JoinersLeaversReportRow>> columns)
    {
        var t = report.Totals;
        List<(string Label, object Value)> summary =
        [
            ("Report", "Joiners & leavers"),
            ("From", report.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("To", report.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Joined", t.Joined),
            ("Left", t.Left),
            ("Leaving", t.Leaving),
            ("Net change", t.NetChange),
        ];
        if (report.FormerStaffIncluded)
        {
            summary.Add(("Headcount at start", (object?)t.StartHeadcount ?? string.Empty));
            summary.Add(("Headcount at end", (object?)t.EndHeadcount ?? string.Empty));
            summary.Add(("Turnover %", (object?)t.TurnoverPercent ?? string.Empty));
            summary.Add(("Note", "Turnover is people who left ÷ the average of the start and end headcount."));
        }
        else
        {
            summary.Add(("Note", "Joiners still employed and in your scope only. People who left or are leaving "
                + "are shown to company-wide viewers and those who can offboard employees."));
        }

        return ReportFileWriter.Xlsx("Joiners and leavers", report.Rows, columns, summary, FileBaseName(report));
    }

    public static ReportFile Csv(
        JoinersLeaversReportResponse report, IReadOnlyList<ReportColumn<JoinersLeaversReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(JoinersLeaversReportResponse report) =>
        $"joiners-leavers-{report.From:yyyy-MM-dd}-to-{report.To:yyyy-MM-dd}";
}
