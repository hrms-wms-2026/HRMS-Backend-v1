using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Reports.Common;

namespace ONEVO.Application.Features.Reports.JoinersLeavers;

/// <summary>
/// Settings → Reports → Joiners &amp; leavers: one row per movement in an inclusive date range. Joined = hire date in
/// range; Left = termination date in range (resigned or terminated); Leaving = offboarding under way with the last
/// working day in range. Movements (JoinersLeaversMovements keys) narrow the rows; empty means all.
/// </summary>
public sealed record GetJoinersLeaversReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, IReadOnlyList<string>? Movements = null)
    : IRequest<Result<JoinersLeaversReportResponse>>;

/// <summary>
/// The full report as a file. Format is "xlsx" (default) or "csv". Columns are row property names
/// (JoinersLeaversReportColumns.All); empty means every column, and employeeNumber + name are always kept.
/// </summary>
public sealed record ExportJoinersLeaversReportQuery(
    DateOnly From, DateOnly To, Guid? DepartmentId, string? Search, string? Format,
    IReadOnlyList<string>? Columns = null, IReadOnlyList<string>? Movements = null)
    : IRequest<Result<ReportFile>>;

public static class JoinersLeaversMovements
{
    public const string Joined = "joined";
    public const string Left = "left";
    public const string Leaving = "leaving";

    public static readonly IReadOnlyList<string> All = [Joined, Left, Leaving];

    public static string Label(string movement) => movement switch
    {
        Joined => "Joined",
        Left => "Left",
        _ => "Leaving",
    };
}

/// <summary>
/// FormerStaffIncluded says whether the viewer may see people who left or are leaving (company-wide coverage or the
/// offboarding permission). Without it the report holds joiners still employed and in the viewer's scope only, and
/// the headcount and turnover totals are null.
/// </summary>
public sealed record JoinersLeaversReportResponse(
    DateOnly From,
    DateOnly To,
    bool FormerStaffIncluded,
    IReadOnlyList<JoinersLeaversReportRow> Rows,
    IReadOnlyList<JoinersLeaversReportOption> Departments,
    JoinersLeaversReportTotals Totals,
    DateTimeOffset GeneratedAt);

/// <summary>
/// One movement. Date is the hire date (Joined) or the last working day (Left, Leaving). Reason, RehireEligible and
/// TenureYears are only filled for leavers.
/// </summary>
public sealed record JoinersLeaversReportRow(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    string? Department,
    string? Position,
    string? EmploymentType,
    string MovementKey,
    string Movement,
    DateOnly Date,
    string Status,
    string? Reason,
    string? RehireEligible,
    decimal? TenureYears);

/// <summary>Headcount and turnover are null unless former staff are included.</summary>
public sealed record JoinersLeaversReportTotals(
    int Rows,
    int Joined,
    int Left,
    int Leaving,
    int NetChange,
    int? StartHeadcount,
    int? EndHeadcount,
    decimal? TurnoverPercent);

public sealed record JoinersLeaversReportOption(Guid Id, string Name);
