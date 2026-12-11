using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.EmployeeDirectory;

/// <summary>The employee directory columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class EmployeeDirectoryReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<EmployeeDirectoryReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("position", "Position", r => r.Position ?? string.Empty),
        new("reportingManager", "Reporting manager", r => r.ReportingManager ?? string.Empty),
        new("employmentType", "Employment type", r => r.EmploymentType ?? string.Empty),
        new("legalEntity", "Company", r => r.LegalEntity ?? string.Empty),
        new("workMode", "Work mode", r => r.WorkMode ?? string.Empty),
        new("email", "Work email", r => r.Email),
        new("status", "Status", r => r.Status),
        new("hireDate", "Hire date", r => r.HireDate),
        new("tenureYears", "Tenure (years)", r => r.TenureYears),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<EmployeeDirectoryReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(
        EmployeeDirectoryReportResponse report, IReadOnlyList<ReportColumn<EmployeeDirectoryReportRow>> columns)
    {
        var t = report.Totals;
        List<(string Label, object Value)> summary =
        [
            ("Report", "Employee directory"),
            ("As of", report.AsOf.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Employees", t.Employees),
            ("Departments", t.Departments),
            ("Joined in the last 90 days", t.RecentJoiners),
            ("Note", "Everyone you can see in the Employees list. People who left are in Joiners & leavers."),
        ];

        return ReportFileWriter.Xlsx("Employee directory", report.Rows, columns, summary, FileBaseName(report));
    }

    public static ReportFile Csv(
        EmployeeDirectoryReportResponse report, IReadOnlyList<ReportColumn<EmployeeDirectoryReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(EmployeeDirectoryReportResponse report) =>
        $"employee-directory-{report.AsOf:yyyy-MM-dd}";
}
