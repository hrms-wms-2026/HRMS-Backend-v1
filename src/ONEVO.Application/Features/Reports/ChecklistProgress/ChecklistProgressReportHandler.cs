using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.Reports.ChecklistProgress;

/// <summary>
/// Onboarding &amp; offboarding progress. Visibility follows Joiners &amp; leavers:
/// <list type="bullet">
/// <item>Viewers who see the whole legal entity (an active company-wide management coverage, or employees:offboard)
/// see every onboarding and offboarding checklist in it.</item>
/// <item>Everyone else sees onboarding checklists of people in their Employees-list scope (relationship visibility,
/// no permission). People who are leaving drop out of that scope, so offboarding is not shown to them.</item>
/// </list>
/// "Today" is the UTC date, as in the employee directory.
/// </summary>
public sealed class ChecklistProgressReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    IEmployeeAuthorityResolver authority,
    IPositionAssignmentRepository assignments,
    IPositionRepository positions,
    IChecklistProgressReadRepository checklists,
    IDateTimeProvider clock)
    : IRequestHandler<GetChecklistProgressReportQuery, Result<ChecklistProgressReportResponse>>,
      IRequestHandler<ExportChecklistProgressReportQuery, Result<ReportFile>>
{
    public async Task<Result<ChecklistProgressReportResponse>> Handle(
        GetChecklistProgressReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<ChecklistProgressReportResponse>.Failure("Access denied.", 403);
        var states = (query.States ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (states.Any(s => !ChecklistProgressStates.All.Contains(s)))
            return Result<ChecklistProgressReportResponse>.Failure("States must be in_progress, overdue or finished.", 400);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<ChecklistProgressReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;

        var wholeCompany = currentUser.HasPermission(PermissionCatalog.Employees.Offboard)
            || await HasCompanyWideCoverageAsync(tenantId, legalEntityId, actor.Id, ct);
        IReadOnlySet<Guid> inScope = new HashSet<Guid>();
        if (!wholeCompany)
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
                return Result<ChecklistProgressReportResponse>.Success(Empty(today, now));
        }

        var tasks = (await checklists.ListAsync(tenantId, legalEntityId, ct))
            .Where(t => wholeCompany || (inScope.Contains(t.EmployeeId) && t.LifecycleType == ChecklistKinds.Onboarding))
            // Older offboarding tasks made before offboarding records have nothing to group them by.
            .Where(t => t.LifecycleType == ChecklistKinds.Onboarding
                || (t.LifecycleType == ChecklistKinds.Offboarding && t.OffboardingRecordId is not null))
            .ToList();

        var groups = tasks
            .GroupBy(t => (t.EmployeeId, t.LifecycleType, t.OffboardingRecordId))
            .ToList();
        var positionNames = groups.Count == 0
            ? new Dictionary<Guid, string>()
            : await employees.ListPositionNamesAsync(tenantId, groups.Select(g => g.Key.EmployeeId).Distinct().ToList(), ct);

        var departments = groups
            .Select(g => g.First())
            .Where(t => t.DepartmentId is not null && !string.IsNullOrWhiteSpace(t.Department))
            .GroupBy(t => t.DepartmentId!.Value)
            .Select(g => new ChecklistProgressReportOption(g.Key, g.First().Department!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = groups
            .Where(g => query.DepartmentId is null || g.First().DepartmentId == query.DepartmentId)
            .Where(g => string.IsNullOrEmpty(search)
                || g.First().Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || g.First().EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || g.Any(t => t.Title.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .Select(g => ToRow(g.ToList(), positionNames.GetValueOrDefault(g.Key.EmployeeId), today))
            .Where(r => states.Count == 0
                || states.Contains(r.StateKey)
                || (states.Contains(ChecklistProgressStates.Overdue) && r.Overdue > 0))
            .OrderBy(r => r.ChecklistKey == ChecklistKinds.Onboarding ? 0 : 1)
            .ThenBy(r => r.StateKey == ChecklistProgressStates.InProgress ? 0 : 1)
            .ThenByDescending(r => r.StartDate)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var totals = new ChecklistProgressReportTotals(
            rows.Count,
            rows.Count(r => r.ChecklistKey == ChecklistKinds.Onboarding),
            rows.Count(r => r.ChecklistKey == ChecklistKinds.Offboarding),
            rows.Count(r => r.StateKey == ChecklistProgressStates.InProgress),
            rows.Count(r => r.StateKey == ChecklistProgressStates.Finished),
            rows.Sum(r => r.Open),
            rows.Sum(r => r.Overdue));

        return Result<ChecklistProgressReportResponse>.Success(new ChecklistProgressReportResponse(
            today, wholeCompany, rows, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportChecklistProgressReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = ChecklistProgressReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetChecklistProgressReportQuery(query.DepartmentId, query.Search, query.States), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? ChecklistProgressReportColumns.Csv(report.Value!, columns)
            : ChecklistProgressReportColumns.Xlsx(report.Value!, columns));
    }

    private static ChecklistProgressReportRow ToRow(
        IReadOnlyList<ChecklistProgressTask> tasks, string? position, DateOnly today)
    {
        var first = tasks[0];
        var offboarding = first.LifecycleType == ChecklistKinds.Offboarding;
        var skipped = tasks.Count(t => t.IsBypassed);
        var done = tasks.Count(t => !t.IsBypassed && t.IsCompleted);
        var open = tasks.Where(t => !t.IsBypassed && !t.IsCompleted).ToList();
        var next = open.OrderBy(t => t.DueDate).ThenBy(t => t.Sequence ?? int.MaxValue).FirstOrDefault();
        var finished = open.Count == 0;
        var state = finished ? ChecklistProgressStates.Finished : ChecklistProgressStates.InProgress;

        return new ChecklistProgressReportRow(
            $"{first.EmployeeId}:{first.LifecycleType}:{first.OffboardingRecordId}",
            first.EmployeeId,
            first.EmployeeNumber,
            first.Name,
            first.Department,
            position,
            first.LifecycleType,
            ChecklistKinds.Label(first.LifecycleType),
            offboarding && first.OffboardingStartedAt is { } started
                ? DateOnly.FromDateTime(started.UtcDateTime)
                : first.HireDate,
            offboarding ? first.LastWorkingDate : null,
            tasks.Count,
            done,
            skipped,
            open.Count,
            open.Count(t => t.DueDate < today),
            Math.Round((done + skipped) * 100m / tasks.Count, 1, MidpointRounding.AwayFromZero),
            next?.Title,
            next?.DueDate,
            state,
            finished ? "Finished" : "In progress");
    }

    /// <summary>An active management coverage record over the whole legal entity, owned by the actor's position. Same
    /// rule as the Joiners &amp; leavers report.</summary>
    private async Task<bool> HasCompanyWideCoverageAsync(Guid tenantId, Guid legalEntityId, Guid actorId, CancellationToken ct)
    {
        var assignment = await assignments.GetActivePrimaryAsync(tenantId, actorId, ct);
        if (assignment is null)
            return false;
        var coverage = await positions.ListCoverageByOwnerPositionAsync(tenantId, legalEntityId, assignment.PositionId, ct);
        return coverage.Any(c => c.Status == ManagementCoverageRecord.StatusActive
            && c.CoveredTargetType == ManagementCoverageRecord.TargetCompany);
    }

    private static ChecklistProgressReportResponse Empty(DateOnly today, DateTimeOffset now) =>
        new(today, false, [], [], new ChecklistProgressReportTotals(0, 0, 0, 0, 0, 0, 0), now);
}
