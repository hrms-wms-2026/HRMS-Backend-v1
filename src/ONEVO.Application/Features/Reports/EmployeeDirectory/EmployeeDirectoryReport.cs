using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.EmployeeDirectory;

/// <summary>
/// Settings → Reports → Employee directory: one row per employee the viewer can see in the Employees list, as of
/// today. EmploymentTypes (employment type codes such as "full_time") narrow the rows; empty means all.
/// </summary>
public sealed record GetEmployeeDirectoryReportQuery(
    Guid? DepartmentId, string? Search, IReadOnlyList<string>? EmploymentTypes = null)
    : IRequest<Result<EmployeeDirectoryReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (EmployeeDirectoryReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportEmployeeDirectoryReportQuery(
    Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? EmploymentTypes = null)
    : IRequest<Result<ReportFile>>;

public static class EmployeeDirectoryEmploymentTypes
{
    public const string FullTime = "full_time";
    public const string PartTime = "part_time";
    public const string Contract = "contract";
    public const string Intern = "intern";

    public static readonly IReadOnlyList<string> All = [FullTime, PartTime, Contract, Intern];
}

public sealed record EmployeeDirectoryReportResponse(
    DateOnly AsOf,
    IReadOnlyList<EmployeeDirectoryReportRow> Rows,
    IReadOnlyList<EmployeeDirectoryReportOption> Departments,
    EmployeeDirectoryReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>One employee. TenureYears is whole years since the hire date, to one decimal place.</summary>
public sealed record EmployeeDirectoryReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string? Position,
    string? ReportingManager,
    string? EmploymentType,
    string? LegalEntity,
    string? WorkMode,
    string Email,
    string Status,
    DateOnly? HireDate,
    decimal? TenureYears);

/// <summary>Employees and departments count the rows; RecentJoiners is rows hired in the last 90 days.</summary>
public sealed record EmployeeDirectoryReportTotals(int Employees, int Departments, int RecentJoiners);

public sealed record EmployeeDirectoryReportOption(Guid Id, string Name);
