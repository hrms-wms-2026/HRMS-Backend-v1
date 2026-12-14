using System.Globalization;
using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using AttendanceHistoryEmployee = ONEVO.Application.Features.TimeAttendance.DTOs.Responses.AttendanceHistoryEmployee;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;
using UserEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.Reports.LeaveApprovals;

/// <summary>
/// Leave approvals report: every leave request of the people the viewer may see (leave:read, the Leave taken report's
/// scope: EmployeeListRead coverage, themselves included) submitted in the range, with its approvers, the final decision
/// and how long it took. Submission and decision times are in the legal entity's timezone.
/// </summary>
public sealed class LeaveApprovalsReportHandler(
    ICurrentUser currentUser,
    IEmployeeRepository employees,
    UserEmployees userEmployees,
    IEmployeeAuthorityResolver authority,
    IAttendanceReadRepository attendance,
    ILeaveRequestReadRepository leave,
    ILegalEntityRepository legalEntities,
    IDateTimeProvider clock)
    : IRequestHandler<GetLeaveApprovalsReportQuery, Result<LeaveApprovalsReportResponse>>,
      IRequestHandler<ExportLeaveApprovalsReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;
    public const string UnknownPerson = "Unknown";
    public const string AutoApproved = "Auto-approved";

    private const string LeaveReadPermission = PermissionCatalog.Leave.Read;

    public async Task<Result<LeaveApprovalsReportResponse>> Handle(GetLeaveApprovalsReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || !currentUser.HasPermission(LeaveReadPermission))
            return Result<LeaveApprovalsReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<LeaveApprovalsReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<LeaveApprovalsReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var filters = (query.Statuses ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (filters.Any(s => !LeaveApprovalsFilters.All.Contains(s)))
            return Result<LeaveApprovalsReportResponse>.Failure(
                "Statuses must be pending, approved, rejected, cancelled or waiting_over_2_days.", 400);
        var statuses = filters.Where(s => s != LeaveApprovalsFilters.WaitingOver2Days).ToHashSet();
        var slowOnly = filters.Contains(LeaveApprovalsFilters.WaitingOver2Days);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var actor = await employees.GetDefaultForUserAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<LeaveApprovalsReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;
        var legalEntity = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        var (timezone, zone) = legalEntity is null
            ? ("UTC", TimeZoneInfo.Utc)
            : ZoneOf(AttendanceScheduleResolver.LocalClock(legalEntity, now));

        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                currentUser.UserId,
                legalEntityId,
                LeaveReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.EmployeeListRead), ct);
        var covered = visibility.EmployeeIds.Distinct().ToList();
        if (covered.Count == 0)
            return Result<LeaveApprovalsReportResponse>.Success(Empty(query, timezone, now));

        var requests = await leave.ListApprovalsForReportAsync(
            tenantId, covered, StartOfLocalDay(query.From, zone), StartOfLocalDay(query.To.AddDays(1), zone), ct);
        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, legalEntityId, covered, ct);
        var people = await employees.ListByIdsAsync(tenantId, covered, ct);

        // Approvers, delegates and deciders may sit outside the viewer's scope; only their names are shown.
        var deciderIds = requests
            .SelectMany(r => r.Approvers.Select(a => a.ApproverEmployeeId)
                .Concat(r.Approvers.Where(a => a.DelegatedFromApproverId is not null).Select(a => a.DelegatedFromApproverId!.Value))
                .Concat(r.Request.ApprovedBy is Guid by ? [by] : []))
            .Where(id => !people.ContainsKey(id))
            .Distinct()
            .ToList();
        var everyone = deciderIds.Count == 0
            ? people
            : people.Concat(await employees.ListByIdsAsync(tenantId, deciderIds, ct))
                .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var onBehalfUserIds = requests.Where(r => r.Request.SubmittedOnBehalfOfBy is not null)
            .Select(r => r.Request.SubmittedOnBehalfOfBy!.Value).Distinct().ToList();
        var submitters = onBehalfUserIds.Count == 0
            ? new Dictionary<Guid, string>()
            : (await userEmployees.GetByUserIdsAsync(tenantId, onBehalfUserIds, ct))
                .GroupBy(e => e.UserId)
                .ToDictionary(g => g.Key, g => FullName(g.First()));

        var departments = covered
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new LeaveApprovalsReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var leaveTypes = requests
            .GroupBy(r => r.Request.LeaveTypeId)
            .Select(g => new LeaveApprovalsReportOption(g.Key, g.First().LeaveTypeName))
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = requests
            .Where(r => query.DepartmentId is null || people.GetValueOrDefault(r.Request.EmployeeId)?.DepartmentId == query.DepartmentId)
            .Where(r => query.LeaveTypeId is null || r.Request.LeaveTypeId == query.LeaveTypeId)
            .Select(r => ToRow(r, identities.GetValueOrDefault(r.Request.EmployeeId), everyone, submitters, zone, now))
            .Where(r => statuses.Count == 0 || statuses.Contains(r.StatusKey))
            .Where(r => !slowOnly || r.DaysWaiting > LeaveApprovalsFilters.SlowWaitDays)
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.LeaveType.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (r.Approvers?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(r => r.SubmittedOn, StringComparer.Ordinal)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var decided = rows.Where(r => r.HoursToDecide is not null).Select(r => r.HoursToDecide!.Value).ToList();
        var waiting = rows.Where(r => r.DaysWaiting is not null).Select(r => r.DaysWaiting!.Value).ToList();
        var totals = new LeaveApprovalsReportTotals(
            rows.Count,
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Count(r => r.StatusKey == LeaveApprovalsFilters.Pending),
            rows.Count(r => r.StatusKey == LeaveApprovalsFilters.Approved),
            rows.Count(r => r.StatusKey == LeaveApprovalsFilters.Rejected),
            rows.Count(r => r.StatusKey == LeaveApprovalsFilters.Cancelled),
            decided.Count == 0 ? null : Math.Round(decided.Average(), 1, MidpointRounding.AwayFromZero),
            waiting.Count == 0 ? null : waiting.Max());

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<LeaveApprovalsReportResponse>.Success(new LeaveApprovalsReportResponse(
            query.From, query.To, timezone, rows.Take(limit).ToList(), rows.Count, departments, leaveTypes, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportLeaveApprovalsReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = LeaveApprovalsReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetLeaveApprovalsReportQuery(
            query.From, query.To, query.DepartmentId, query.LeaveTypeId, query.Search, query.Statuses), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? LeaveApprovalsReportColumns.Csv(report.Value!, columns)
            : LeaveApprovalsReportColumns.Xlsx(report.Value!, columns));
    }

    private static LeaveApprovalsReportRow ToRow(
        LeaveApprovalReportRequest source,
        AttendanceHistoryEmployee? identity,
        IReadOnlyDictionary<Guid, EmployeeEntity> people,
        IReadOnlyDictionary<Guid, string> submitters,
        TimeZoneInfo zone,
        DateTimeOffset now)
    {
        var request = source.Request;
        var partlyCancelled = request.Status == LeaveRequestStatuses.Cancelled && request.PartialCancelEffectiveDate is not null;
        var statusKey = partlyCancelled ? LeaveApprovalsFilters.Approved : request.Status switch
        {
            LeaveRequestStatuses.Pending => LeaveApprovalsFilters.Pending,
            LeaveRequestStatuses.Approved => LeaveApprovalsFilters.Approved,
            LeaveRequestStatuses.Rejected => LeaveApprovalsFilters.Rejected,
            _ => LeaveApprovalsFilters.Cancelled,
        };
        var status = partlyCancelled ? "Partly cancelled" : StatusLabel(statusKey);

        string Name(Guid id) => people.TryGetValue(id, out var p) ? FullName(p) : UnknownPerson;

        // The final decision. A cancelled request keeps the approval it had before it was cancelled.
        var auto = source.ApprovalMode == LeaveApprovalModes.None
            || (source.Approvers.Count == 0 && request.ApprovedAt is not null && request.ApprovedBy is null);
        DateTimeOffset? decidedAt = null;
        string? decidedBy = null;
        if (request.Status == LeaveRequestStatuses.Rejected)
        {
            var rejection = source.Approvers
                .Where(a => a.Status == LeaveRequestApproverStatuses.Rejected && a.DecidedAt is not null)
                .MaxBy(a => a.DecidedAt);
            decidedAt = rejection?.DecidedAt ?? request.UpdatedAt;
            decidedBy = rejection is null ? null : Name(rejection.ApproverEmployeeId);
        }
        else if (request.Status != LeaveRequestStatuses.Pending && request.ApprovedAt is { } approvedAt)
        {
            decidedAt = approvedAt;
            decidedBy = auto ? AutoApproved : request.ApprovedBy is Guid by ? Name(by) : null;
        }

        var hoursToDecide = decidedAt is { } at && !auto
            ? Math.Round((decimal)Math.Max(0, (at - request.CreatedAt).TotalHours), 1, MidpointRounding.AwayFromZero)
            : (decimal?)null;
        var daysWaiting = statusKey == LeaveApprovalsFilters.Pending
            ? (int)Math.Max(0, Math.Floor((now - request.CreatedAt).TotalDays))
            : (int?)null;

        var separator = source.ApprovalMode == LeaveApprovalModes.InOrder ? " → " : ", ";
        var approvers = source.Approvers.Count == 0
            ? null
            : string.Join(separator, source.Approvers.Select(a => $"{Name(a.ApproverEmployeeId)} ({ApproverLabel(a.Status)})"));
        var delegates = source.Approvers.Where(a => a.DelegatedFromApproverId is not null)
            .Select(a => $"{Name(a.ApproverEmployeeId)} for {Name(a.DelegatedFromApproverId!.Value)}")
            .ToList();
        var comment = source.Approvers
            .Where(a => a.DecidedAt is not null && !string.IsNullOrWhiteSpace(a.Comment))
            .MaxBy(a => a.DecidedAt)?.Comment?.Trim();
        var onBehalf = request.SubmittedOnBehalfOfBy is not null;
        var employeeName = identity?.DisplayName ?? UnknownPerson;

        return new LeaveApprovalsReportRow(
            request.Id,
            request.EmployeeId,
            identity?.EmployeeNumber ?? string.Empty,
            employeeName,
            identity?.Department,
            source.LeaveTypeName,
            DateOnly.FromDateTime(request.StartAt.UtcDateTime),
            LastDay(request.EndAt),
            request.TotalHours,
            Stamp(request.CreatedAt, zone),
            statusKey,
            status,
            approvers,
            decidedBy,
            decidedAt is { } d ? Stamp(d, zone) : null,
            hoursToDecide,
            daysWaiting,
            RuleLabel(source.ApprovalMode),
            delegates.Count == 0 ? null : string.Join(", ", delegates),
            onBehalf ? "Yes" : "No",
            onBehalf ? submitters.GetValueOrDefault(request.SubmittedOnBehalfOfBy!.Value) ?? UnknownPerson : employeeName,
            request.NoticePeriodMissed ? "Yes" : "No",
            comment);
    }

    private static string StatusLabel(string key) => key switch
    {
        LeaveApprovalsFilters.Pending => "Pending",
        LeaveApprovalsFilters.Approved => "Approved",
        LeaveApprovalsFilters.Rejected => "Rejected",
        _ => "Cancelled",
    };

    private static string ApproverLabel(string status) => status switch
    {
        LeaveRequestApproverStatuses.Approved => "approved",
        LeaveRequestApproverStatuses.Rejected => "rejected",
        LeaveRequestApproverStatuses.Skipped => "skipped",
        LeaveRequestApproverStatuses.Cancelled => "cancelled",
        _ => "pending",
    };

    private static string? RuleLabel(string? mode) => mode switch
    {
        LeaveApprovalModes.AnyOne => "Any one approver",
        LeaveApprovalModes.AllMustApprove => "All must approve",
        LeaveApprovalModes.InOrder => "In order",
        LeaveApprovalModes.None => "No approval",
        _ => null,
    };

    private static string FullName(EmployeeEntity e) => $"{e.FirstName} {e.LastName}".Trim();

    private static string Stamp(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>The last day an end instant covers: midnight exactly belongs to the day before (as in Leave taken).</summary>
    private static DateOnly LastDay(DateTimeOffset endAt)
    {
        var utc = endAt.UtcDateTime;
        var day = DateOnly.FromDateTime(utc);
        return utc.TimeOfDay == TimeSpan.Zero ? day.AddDays(-1) : day;
    }

    /// <summary>Local midnight of the day as an instant (a skipped midnight moves to the first valid local time).</summary>
    private static DateTimeOffset StartOfLocalDay(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static (string Timezone, TimeZoneInfo Zone) ZoneOf(AttendanceLocalClock clock) => (clock.Timezone, clock.TimeZone);

    private static LeaveApprovalsReportResponse Empty(GetLeaveApprovalsReportQuery query, string timezone, DateTimeOffset now) =>
        new(query.From, query.To, timezone, [], 0, [], [], new LeaveApprovalsReportTotals(0, 0, 0, 0, 0, 0, null, null), now);
}
