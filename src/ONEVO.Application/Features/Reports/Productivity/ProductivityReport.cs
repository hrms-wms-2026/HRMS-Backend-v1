using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.Productivity;

/// <summary>
/// Settings → Reports → Productivity summary: one row per visible employee for the inclusive date range, from the
/// nightly activity daily summaries. Days from today on are not counted (the nightly job has not written them yet),
/// so the figures run up to CountedTo.
/// </summary>
public sealed record GetProductivitySummaryQuery(DateOnly From, DateOnly To, Guid? DepartmentId, string? Search)
    : IRequest<Result<ProductivityReportResponse>>;

/// <summary>
/// The report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (ProductivityReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportProductivitySummaryQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null)
    : IRequest<Result<ReportFile>>;

public sealed record ProductivityReportResponse(
    DateOnly From,
    DateOnly To,
    /// <summary>The last day counted (yesterday at most); null when the whole range is today or later.</summary>
    DateOnly? CountedTo,
    IReadOnlyList<ProductivityReportRow> Rows,
    IReadOnlyList<ProductivityReportDepartment> Departments,
    ProductivityReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One employee. Hours are null when the employee has no monitoring data in the range (DaysWithData is 0), so a gap
/// reads as "no data", not as zero activity. WorkedHours come from attendance clock in/out over the same days.
/// </summary>
public sealed record ProductivityReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    int DaysWithData,
    decimal? WorkedHours,
    decimal? ActiveHours,
    decimal? IdleHours,
    decimal? MeetingHours,
    decimal? FocusHours,
    decimal? WorkAppHours,
    decimal? PersonalAppHours,
    decimal? UnknownAppHours,
    decimal? ActivePercent,
    decimal? ActivityScore,
    decimal? DataCoverage);

public sealed record ProductivityReportDepartment(Guid Id, string Name);

public sealed record ProductivityReportTotals(
    int Employees,
    int DaysWithData,
    decimal WorkedHours,
    decimal ActiveHours,
    decimal IdleHours,
    decimal MeetingHours,
    decimal FocusHours,
    decimal WorkAppHours,
    decimal PersonalAppHours,
    decimal UnknownAppHours,
    decimal? ActivePercent);
