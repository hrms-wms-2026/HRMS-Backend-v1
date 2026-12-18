using System.Globalization;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeHierarchyClosure.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Meetings.Services;
using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Features.WorkManagement.Meetings.Entities;
using AttendanceHistoryEmployee = ONEVO.Application.Features.TimeAttendance.DTOs.Responses.AttendanceHistoryEmployee;
using PeopleRepository = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.Reports.MeetingAttendance;

/// <summary>
/// Meeting attendance report. Who may be listed follows the reporting-line attendance view on the employee profile
/// (EmployeeMeetingAttendanceService): the viewer themself and every employee below them in their current reporting line,
/// with no permission, role, HR or Owner shortcut. The report further keeps only the viewer's legal entity, whose
/// timezone it uses. A private meeting is masked (title and organizer) on everyone's rows but the viewer's own, and
/// search only ever sees the masked text.
/// </summary>
public sealed class MeetingAttendanceReportHandler(
    ICurrentUser currentUser,
    PeopleRepository employees,
    IEmployeeHierarchyClosureRepository hierarchy,
    IAttendanceReadRepository attendance,
    IMeetingAttendanceRepository meetings,
    IMeetingRepository occurrences,
    ILegalEntityRepository legalEntities,
    IDateTimeProvider clock)
    : IRequestHandler<GetMeetingAttendanceReportQuery, Result<MeetingAttendanceReportResponse>>,
      IRequestHandler<ExportMeetingAttendanceReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;
    public const string UnknownPerson = "Unknown";
    public const string AllDay = "All day";
    public const string NoMeetingLink = "No meeting link";

    public async Task<Result<MeetingAttendanceReportResponse>> Handle(GetMeetingAttendanceReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<MeetingAttendanceReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<MeetingAttendanceReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<MeetingAttendanceReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var filters = (query.Outcomes ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (filters.Any(s => !MeetingAttendanceFilters.All.Contains(s)))
            return Result<MeetingAttendanceReportResponse>.Failure(
                "Outcomes must be joined, no_join_recorded, unknown, not_tracked or late_or_left_early.", 400);
        var outcomes = filters.Where(s => s != MeetingAttendanceFilters.LateOrLeftEarly).ToHashSet();
        var lateOnly = filters.Contains(MeetingAttendanceFilters.LateOrLeftEarly);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        // The same caller lookup as the profile's reporting-line view.
        var actor = await employees.GetByUserIdAsync(tenantId, currentUser.UserId, ct);
        if (actor?.LegalEntityId is null)
            return Result<MeetingAttendanceReportResponse>.Failure("Current employee record was not found.", 404);
        var legalEntityId = actor.LegalEntityId.Value;
        var legalEntity = await legalEntities.GetByIdForTenantAsync(tenantId, legalEntityId, ct);
        var (timezone, zone) = legalEntity is null
            ? ("UTC", TimeZoneInfo.Utc)
            : ZoneOf(AttendanceScheduleResolver.LocalClock(legalEntity, now));

        var below = await hierarchy.GetDescendantEmployeeIdsAsync(tenantId, actor.Id, ct);
        var candidates = below.Append(actor.Id).Distinct().ToList();
        var people = await employees.ListByIdsAsync(tenantId, candidates, ct);
        var visible = candidates
            .Where(id => id == actor.Id || people.GetValueOrDefault(id)?.LegalEntityId == legalEntityId)
            .ToList();

        var windowFrom = StartOfLocalDay(query.From, zone);
        var windowTo = StartOfLocalDay(query.To.AddDays(1), zone);
        var found = await meetings.ListReportOccurrencesAsync(tenantId, visible, windowFrom, windowTo, now, ct);
        // Titles come from the occurrence's task, as on the profile; a removed occurrence (split surplus) keeps its
        // meeting_details row but not its task, so it is not listed.
        var titles = (await occurrences.ListOccurrencesByTaskIdsAsync(
                tenantId, found.Select(i => i.TaskId).Distinct().ToList(), ct))
            .ToDictionary(r => r.Details.TaskId, r => r.Title);
        var items = found.Where(i => titles.ContainsKey(i.TaskId)).ToList();
        var identities = await attendance.ListEmployeeIdentitiesAsync(tenantId, legalEntityId, visible, ct);
        var organizerIds = items.Select(i => i.OrganizerEmployeeId).Where(id => !people.ContainsKey(id)).Distinct().ToList();
        var organizers = organizerIds.Count == 0
            ? people
            : people.Concat(await employees.ListByIdsAsync(tenantId, organizerIds, ct))
                .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.First().Value);

        var departments = visible
            .Select(id => (Id: people.GetValueOrDefault(id)?.DepartmentId, Name: identities.GetValueOrDefault(id)?.Department))
            .Where(d => d.Id is not null && d.Name is not null)
            .GroupBy(d => d.Id!.Value)
            .Select(g => new MeetingAttendanceReportOption(g.Key, g.First().Name!))
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var rows = items
            .Where(i => query.DepartmentId is null || people.GetValueOrDefault(i.EmployeeId)?.DepartmentId == query.DepartmentId)
            .Select(i => ToRow(i, titles[i.TaskId], identities.GetValueOrDefault(i.EmployeeId),
                OrganizerName(organizers, i.OrganizerEmployeeId),
                masked: i.IsPrivate && i.EmployeeId != actor.Id, zone))
            .Where(r => outcomes.Count == 0 || outcomes.Contains(r.OutcomeKey))
            .Where(r => !lateOnly || r.LateMinutes > MeetingAttendanceFilters.LateThresholdMinutes
                || r.LeftEarlyMinutes > MeetingAttendanceFilters.LateThresholdMinutes)
            // Search runs on the row as shown, so a masked title can never be found by guessing it.
            .Where(r => string.IsNullOrEmpty(search)
                || r.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.EmployeeNumber.Contains(search, StringComparison.OrdinalIgnoreCase)
                || r.Meeting.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (r.Organizer?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(r => r.Date)
            .ThenBy(r => r.Time, StringComparer.Ordinal)
            .ThenBy(r => r.Meeting, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.EmployeeNumber, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var percents = rows.Where(r => r.AttendedPercent is not null).Select(r => r.AttendedPercent!.Value).ToList();
        var totals = new MeetingAttendanceReportTotals(
            rows.Count,
            rows.Select(r => r.EmployeeId).Distinct().Count(),
            rows.Select(r => r.MeetingId).Distinct().Count(),
            rows.Count(r => r.OutcomeKey == MeetingAttendanceFilters.Joined),
            rows.Count(r => r.OutcomeKey == MeetingAttendanceFilters.NoJoinRecorded),
            rows.Count(r => r.OutcomeKey == MeetingAttendanceFilters.Unknown),
            rows.Count(r => r.OutcomeKey == MeetingAttendanceFilters.NotTracked),
            percents.Count == 0 ? null : Math.Round(percents.Average(), 1, MidpointRounding.AwayFromZero));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<MeetingAttendanceReportResponse>.Success(new MeetingAttendanceReportResponse(
            query.From, query.To, timezone, rows.Take(limit).ToList(), rows.Count, departments, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportMeetingAttendanceReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = MeetingAttendanceReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetMeetingAttendanceReportQuery(
            query.From, query.To, query.DepartmentId, query.Search, query.Outcomes), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? MeetingAttendanceReportColumns.Csv(report.Value!, columns)
            : MeetingAttendanceReportColumns.Xlsx(report.Value!, columns));
    }

    private static MeetingAttendanceReportRow ToRow(
        MeetingAttendanceReportItem i, string title, AttendanceHistoryEmployee? identity, string? organizer, bool masked,
        TimeZoneInfo zone)
    {
        var status = i.AttendanceStatus ?? MeetingAttendanceStatuses.NotApplicable;
        var joined = i.Intervals.Count > 0;
        // The profile view's outcome rule, with "not applicable" (no online meeting) split out as not tracked.
        var outcome = joined ? MeetingAttendanceFilters.Joined
            : status == MeetingAttendanceStatuses.Synced ? MeetingAttendanceFilters.NoJoinRecorded
            : status == MeetingAttendanceStatuses.NotApplicable ? MeetingAttendanceFilters.NotTracked
            : MeetingAttendanceFilters.Unknown;

        var scheduledSeconds = Math.Max(0, (i.EndAt - i.StartAt).TotalSeconds);
        var attendedSeconds = joined ? MeetingAttendanceMatcher.Union(i.Intervals, i.EndAt).TotalSeconds : 0;
        var known = outcome is MeetingAttendanceFilters.Joined or MeetingAttendanceFilters.NoJoinRecorded;
        var timed = !i.IsAllDay && scheduledSeconds > 0;

        int? late = null, leftEarly = null;
        string? firstJoined = null, lastLeft = null;
        if (joined)
        {
            var first = i.Intervals.Min(x => x.Joined);
            firstJoined = Clock(first, zone);
            // An interval still open counts as present until the meeting's end, as the minutes attended do.
            var last = i.Intervals.Max(x => x.Left ?? (i.EndAt > x.Joined ? i.EndAt : x.Joined));
            lastLeft = i.Intervals.Any(x => x.Left is null) ? null : Clock(last, zone);
            if (timed)
            {
                late = (int)Math.Max(0, Math.Floor((first - i.StartAt).TotalMinutes));
                leftEarly = (int)Math.Max(0, Math.Floor((i.EndAt - last).TotalMinutes));
            }
        }

        var localStart = TimeZoneInfo.ConvertTime(i.StartAt, zone);
        return new MeetingAttendanceReportRow(
            i.TaskId,
            i.EmployeeId,
            identity?.EmployeeNumber ?? string.Empty,
            identity?.DisplayName ?? UnknownPerson,
            identity?.Department,
            DateOnly.FromDateTime(localStart.DateTime),
            i.IsAllDay ? AllDay : $"{Clock(i.StartAt, zone)}–{Clock(i.EndAt, zone)}",
            masked ? MeetingPrivacy.MaskedTitle : title,
            masked ? null : organizer,
            outcome,
            OutcomeLabel(outcome),
            known ? (int)Math.Floor(attendedSeconds / 60) : null,
            known && timed ? Math.Min(100m, Math.Round((decimal)(attendedSeconds / scheduledSeconds * 100), 1, MidpointRounding.AwayFromZero)) : null,
            late,
            leftEarly,
            firstJoined,
            lastLeft,
            (int)Math.Floor(scheduledSeconds / 60),
            SourceLabel(i.Provider));
    }

    private static string? OrganizerName(
        IReadOnlyDictionary<Guid, ONEVO.Domain.Features.CoreHr.Entities.Employee> people, Guid organizerId) =>
        people.TryGetValue(organizerId, out var organizer) ? $"{organizer.FirstName} {organizer.LastName}".Trim() : null;

    private static string OutcomeLabel(string outcome) => outcome switch
    {
        MeetingAttendanceFilters.Joined => "Joined",
        MeetingAttendanceFilters.NoJoinRecorded => "No join recorded",
        MeetingAttendanceFilters.NotTracked => "Not tracked",
        _ => "Unknown",
    };

    private static string SourceLabel(string? provider) => provider switch
    {
        null or "" => NoMeetingLink,
        CalendarEventMeetingProviders.MicrosoftTeams => "Microsoft Teams",
        CalendarEventMeetingProviders.Zoom => "Zoom",
        _ => provider,
    };

    private static string Clock(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Local midnight of the day as an instant (a skipped midnight moves to the first valid local time).</summary>
    private static DateTimeOffset StartOfLocalDay(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static (string Timezone, TimeZoneInfo Zone) ZoneOf(AttendanceLocalClock clock) => (clock.Timezone, clock.TimeZone);
}
