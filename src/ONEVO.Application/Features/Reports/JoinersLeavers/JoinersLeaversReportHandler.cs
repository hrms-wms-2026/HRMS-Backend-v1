using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Lookups;

namespace ONEVO.Application.Features.Reports.JoinersLeavers;

/// <summary>
/// Joiners &amp; leavers. Visibility:
/// <list type="bullet">
/// <item>Everyone sees joiners who are still active and in their Employees-list scope (relationship visibility, the
/// same rule as the Employees list, which needs no permission).</item>
/// <item>People who left or are leaving drop out of that scope, so they are shown only to viewers who can see the whole
/// legal entity: an active company-wide management coverage, or the employees:offboard permission (the people who
/// already run offboarding). Those viewers see every movement in the legal entity, plus headcount and turnover.</item>
/// </list>
/// </summary>
public sealed class JoinersLeaversReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IPositionAssignmentRepository assignments,
    IPositionRepository positions,
    IEmployeeMovementReadRepository movements,
    IDateTimeProvider clock)
    : IRequestHandler<GetJoinersLeaversReportQuery, Result<JoinersLeaversReportResponse>>,
      IRequestHandler<ExportJoinersLeaversReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;

    private static readonly JoinersLeaversReportTotals EmptyTotals = new(0, 0, 0, 0, 0, null, null, null);

    public async Task<Result<JoinersLeaversReportResponse>> Handle(GetJoinersLeaversReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<JoinersLeaversReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<JoinersLeaversReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<JoinersLeaversReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);

        var wanted = (query.Movements ?? []).Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim().ToLowerInvariant()).ToHashSet();
        if (wanted.Any(m => !JoinersLeaversMovements.All.Contains(m)))
            return Result<JoinersLeaversReportResponse>.Failure("One or more movements are not part of this report.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<JoinersLeaversReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;

        var formerStaff = currentUser.HasPermission(PermissionCatalog.Employees.Offboard)
            || await HasCompanyWideCoverageAsync(tenantId, legalEntityId, actor.Id, ct);
        IReadOnlySet<Guid> inScope = new HashSet<Guid>();
        if (!formerStaff)
        {
            var visibility = await authority.ResolveVisibilityAsync(
                new EmployeeAuthorityVisibilityRequest(
                    currentUser.UserId,
                    legalEntityId,
                    EmployeeAuthorityVisibilityRequest.RelationshipOnly,
                    IncludeSelf: true,
                    EmployeeAuthorityPurpose.EmployeeListRead), ct);
            inScope = visibility.EmployeeIds.ToHashSet();
            if (inScope.Count == 0)
                return Result<JoinersLeaversReportResponse>.Success(new JoinersLeaversReportResponse(
                    query.From, query.To, false, [], [], EmptyTotals, now));
        }

        var records = (await movements.ListAsync(tenantId, legalEntityId, query.From, query.To, ct))
            .Where(r => formerStaff || inScope.Contains(r.EmployeeId))
            .ToList();

        var departments = records
            .Where(r => r.DepartmentId is not null && !string.IsNullOrWhiteSpace(r.Department))
            .GroupBy(r => r.DepartmentId!.Value)
            .Select(g => new JoinersLeaversReportOption(g.Key, g.First().Department!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var inDepartment = records.Where(r => query.DepartmentId is null || r.DepartmentId == query.DepartmentId).ToList();
        var search = query.Search?.Trim();
        var allRows = new List<JoinersLeaversReportRow>();
        foreach (var record in inDepartment)
        {
            if (!string.IsNullOrEmpty(search)
                && !record.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !record.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase))
                continue;

            if (InRange(record.HireDate, query))
                allRows.Add(Row(record, JoinersLeaversMovements.Joined, record.HireDate, formerStaff));
            if (!formerStaff)
                continue;
            if (HasLeft(record) && InRange(record.TerminationDate!.Value, query))
                allRows.Add(Row(record, JoinersLeaversMovements.Left, record.TerminationDate.Value, true));
            if (IsLeaving(record) && InRange(record.Offboarding!.LastWorkingDate, query))
                allRows.Add(Row(record, JoinersLeaversMovements.Leaving, record.Offboarding.LastWorkingDate, true));
        }

        var rows = allRows
            .Where(r => wanted.Count == 0 || wanted.Contains(r.MovementKey))
            .OrderBy(r => r.Date)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var joined = rows.Count(r => r.MovementKey == JoinersLeaversMovements.Joined);
        var left = rows.Count(r => r.MovementKey == JoinersLeaversMovements.Left);
        var leaving = rows.Count(r => r.MovementKey == JoinersLeaversMovements.Leaving);
        int? start = null, end = null;
        decimal? turnover = null;
        if (formerStaff)
        {
            // Headcount follows the department filter but not search or the movement chips.
            start = inDepartment.Count(r => EmployedOn(r, query.From));
            end = inDepartment.Count(r => EmployedOn(r, query.To));
            var leftInRange = inDepartment.Count(r => HasLeft(r) && InRange(r.TerminationDate!.Value, query));
            var average = (start.Value + end.Value) / 2m;
            turnover = average > 0 ? Math.Round(leftInRange * 100m / average, 1, MidpointRounding.AwayFromZero) : null;
        }

        var totals = new JoinersLeaversReportTotals(rows.Count, joined, left, leaving, joined - left, start, end, turnover);
        return Result<JoinersLeaversReportResponse>.Success(new JoinersLeaversReportResponse(
            query.From, query.To, formerStaff, rows, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportJoinersLeaversReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = JoinersLeaversReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetJoinersLeaversReportQuery(
            query.From, query.To, query.DepartmentId, query.Search, query.Movements), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? JoinersLeaversReportColumns.Csv(report.Value!, columns)
            : JoinersLeaversReportColumns.Xlsx(report.Value!, columns));
    }

    /// <summary>An active management coverage record over the whole legal entity, owned by the actor's position.</summary>
    private async Task<bool> HasCompanyWideCoverageAsync(Guid tenantId, Guid legalEntityId, Guid actorId, CancellationToken ct)
    {
        var assignment = await assignments.GetActivePrimaryAsync(tenantId, actorId, ct);
        if (assignment is null)
            return false;
        var coverage = await positions.ListCoverageByOwnerPositionAsync(tenantId, legalEntityId, assignment.PositionId, ct);
        return coverage.Any(c => c.Status == ManagementCoverageRecord.StatusActive
            && c.CoveredTargetType == ManagementCoverageRecord.TargetCompany);
    }

    private static bool InRange(DateOnly date, GetJoinersLeaversReportQuery query) => date >= query.From && date <= query.To;

    private static bool HasLeft(EmployeeMovementRecord r) =>
        r.TerminationDate is not null
        && r.EmploymentStatusId is EmploymentStatusIds.Terminated or EmploymentStatusIds.Resigned;

    private static bool IsLeaving(EmployeeMovementRecord r) =>
        r.EmploymentStatusId == EmploymentStatusIds.Offboarding
        && r.Offboarding is { Status: OffboardingRecordStatuses.Initiated or OffboardingRecordStatuses.InProgress };

    /// <summary>Hired by the day and not yet gone: the last working day still counts as employed.</summary>
    private static bool EmployedOn(EmployeeMovementRecord r, DateOnly day)
    {
        if (r.HireDate > day)
            return false;
        if (r.TerminationDate is { } last)
            return last >= day;
        return r.EmploymentStatusId is not (EmploymentStatusIds.Terminated or EmploymentStatusIds.Resigned);
    }

    private static JoinersLeaversReportRow Row(
        EmployeeMovementRecord r, string movement, DateOnly date, bool formerStaff)
    {
        var leaver = movement != JoinersLeaversMovements.Joined;
        return new JoinersLeaversReportRow(
            r.EmployeeId,
            r.EmployeeNumber,
            r.Name,
            r.Department,
            r.Position,
            r.EmploymentType,
            movement,
            JoinersLeaversMovements.Label(movement),
            date,
            StatusLabel(r.EmploymentStatusId),
            leaver && formerStaff ? Words(r.Offboarding?.Reason) : null,
            leaver && formerStaff ? Words(r.Offboarding?.RehireEligibility) : null,
            leaver ? Math.Round((date.DayNumber - r.HireDate.DayNumber) / 365.25m, 1, MidpointRounding.AwayFromZero) : null);
    }

    private static string StatusLabel(int statusId) => statusId switch
    {
        EmploymentStatusIds.Active => "Active",
        EmploymentStatusIds.OnLeave => "On time off",
        EmploymentStatusIds.Suspended => "Suspended",
        EmploymentStatusIds.Terminated => "Terminated",
        EmploymentStatusIds.Offboarding => "Offboarding",
        EmploymentStatusIds.Resigned => "Resigned",
        _ => "Unknown",
    };

    /// <summary>"contract_end" → "Contract end".</summary>
    private static string? Words(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        var words = code.Trim().Replace('_', ' ').Replace('-', ' ');
        return char.ToUpperInvariant(words[0]) + words[1..];
    }
}
