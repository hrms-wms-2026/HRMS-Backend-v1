using System.Globalization;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.LeaveBalance;

/// <summary>The Leave balance report's columns, written by ReportFileWriter as .xlsx or .csv.</summary>
public static class LeaveBalanceReportColumns
{
    /// <summary>Every column, in file order. Keys match the JSON row's property names.</summary>
    public static readonly IReadOnlyList<ReportColumn<LeaveBalanceReportRow>> All =
    [
        new("employeeNumber", "Employee No", r => r.EmployeeNumber),
        new("name", "Name", r => r.Name),
        new("department", "Department", r => r.Department ?? string.Empty),
        new("legalEntity", "Legal entity", r => r.LegalEntity ?? string.Empty),
        new("leaveType", "Time off type", r => r.LeaveType),
        new("entitledHours", "Entitled (hours)", r => r.EntitledHours),
        new("carriedForwardHours", "Carried forward (hours)", r => r.CarriedForwardHours),
        new("usedHours", "Used (hours)", r => r.UsedHours),
        new("pendingHours", "Pending (hours)", r => r.PendingHours),
        new("remainingHours", "Remaining (hours)", r => r.RemainingHours),
        new("source", "Source", r => r.Source),
    ];

    /// <summary>Always written, so every row says who it is.</summary>
    public static readonly IReadOnlyList<string> RequiredKeys = ["employeeNumber", "name"];

    public static IReadOnlyList<ReportColumn<LeaveBalanceReportRow>>? Resolve(IReadOnlyCollection<string>? keys) =>
        ReportFileWriter.Resolve(All, RequiredKeys, keys);

    public static ReportFile Xlsx(LeaveBalanceReportResponse report, IReadOnlyList<ReportColumn<LeaveBalanceReportRow>> columns) =>
        ReportFileWriter.Xlsx("Time off balance", report.Rows, columns,
        [
            ("Report", "Time off balance"),
            ("Year", report.Year),
            ("Generated (UTC)", report.GeneratedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)),
            ("Rows", report.Totals.Rows),
            ("Employees", report.Totals.Employees),
            ("Remaining hours", report.Totals.RemainingHours),
            ("Negative balances", report.Totals.NegativeRows),
            ("Note", "Hours as on Settings → Time Off → Entitlements. Remaining = entitled + carried forward − used − pending."),
        ], FileBaseName(report));

    public static ReportFile Csv(LeaveBalanceReportResponse report, IReadOnlyList<ReportColumn<LeaveBalanceReportRow>> columns) =>
        ReportFileWriter.Csv(report.Rows, columns, FileBaseName(report));

    private static string FileBaseName(LeaveBalanceReportResponse report) => $"time-off-balance-{report.Year}";
}
