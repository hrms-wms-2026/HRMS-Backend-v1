using System.Text.Json;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.Reports.Common;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Sprints.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;
using ONEVO.Domain.Features.WorkManagement.Sprints.Entities;

namespace ONEVO.Application.Features.Reports.MilestoneProgress;

/// <summary>
/// Milestone progress report. Scope is the Projects screen's: the active projects the caller is an active member of
/// (work project visibility is relationship-based, so there is no permission to widen it). "Today" is the caller's
/// legal entity's. Hours logged are all clocked time on the milestone's tasks, by anyone, as Project hours counts a
/// task's total.
/// </summary>
public sealed class MilestoneProgressReportHandler(
    ICurrentUser currentUser,
    ICallerIdentityResolver identity,
    IEmployeeRepository employees,
    ILegalEntityRepository legalEntities,
    IMilestoneProgressReadRepository milestones,
    ITaskHoursReadRepository taskHours,
    IDateTimeProvider clock)
    : IRequestHandler<GetMilestoneProgressReportQuery, Result<MilestoneProgressReportResponse>>,
      IRequestHandler<ExportMilestoneProgressReportQuery, Result<ReportFile>>
{
    public const int MaxRangeDays = 92;
    public const int MaxPreviewRows = 500;

    public async Task<Result<MilestoneProgressReportResponse>> Handle(GetMilestoneProgressReportQuery query, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || currentUser.TenantId == Guid.Empty)
            return Result<MilestoneProgressReportResponse>.Failure("Access denied.", 403);
        if (query.To < query.From)
            return Result<MilestoneProgressReportResponse>.Failure("The end date must be on or after the start date.", 400);
        if (query.To.DayNumber - query.From.DayNumber + 1 > MaxRangeDays)
            return Result<MilestoneProgressReportResponse>.Failure($"Pick a range of {MaxRangeDays} days or fewer.", 400);
        var filters = (query.Statuses ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim().ToLowerInvariant()).ToHashSet();
        if (filters.Any(s => !MilestoneProgressFilters.All.Contains(s)))
            return Result<MilestoneProgressReportResponse>.Failure(
                "Statuses must be draft, active, complete, achieved or running_late.", 400);
        var statuses = filters.Where(s => s != MilestoneProgressFilters.RunningLate).ToHashSet();
        var lateOnly = filters.Contains(MilestoneProgressFilters.RunningLate);

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var callerId = await identity.ResolveCallerEmployeeIdAsync(tenantId, currentUser.UserId, ct);
        if (callerId is null)
            return Result<MilestoneProgressReportResponse>.Failure("Current employee record was not found.", 404);
        var caller = (await employees.ListByIdsAsync(tenantId, [callerId.Value], ct)).GetValueOrDefault(callerId.Value);
        var legalEntity = caller?.LegalEntityId is Guid le ? await legalEntities.GetByIdForTenantAsync(tenantId, le, ct) : null;
        var (timezone, zone) = legalEntity is null
            ? ("UTC", TimeZoneInfo.Utc)
            : ZoneOf(AttendanceScheduleResolver.LocalClock(legalEntity, now));
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        var items = await milestones.ListForMemberAsync(tenantId, callerId.Value, query.From, query.To, ct);
        var projects = items
            .GroupBy(i => i.ProjectId)
            .Select(g => new MilestoneProgressReportOption(g.Key, g.First().Project))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var search = query.Search?.Trim();
        var listed = items
            .Where(i => query.ProjectId is null || i.ProjectId == query.ProjectId)
            .Where(i => string.IsNullOrEmpty(search)
                || i.Project.Contains(search, StringComparison.OrdinalIgnoreCase)
                || i.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var taskIds = listed.SelectMany(i => i.Tasks.Select(t => t.TaskId)).Distinct().ToList();
        var minutes = new Dictionary<Guid, double>();
        if (taskIds.Count > 0)
        {
            foreach (var session in await taskHours.ListSessionsForTasksAsync(tenantId, taskIds, ct))
            {
                var span = ((session.ClockOut ?? now) - session.ClockIn).TotalMinutes;
                if (span > 0)
                    minutes[session.TaskId] = minutes.GetValueOrDefault(session.TaskId) + span;
            }
        }

        var creatorIds = listed.Where(i => i.CreatedByEmployeeId is not null)
            .Select(i => i.CreatedByEmployeeId!.Value).Distinct().ToList();
        var names = creatorIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await identity.ResolveDisplayNamesByEmployeeIdAsync(tenantId, creatorIds, ct);

        var rows = listed
            .Select(i => ToRow(i, today, zone, minutes, names))
            .Where(r => statuses.Count == 0 || statuses.Contains(r.StatusKey))
            .Where(r => !lateOnly || r.RunningLate)
            .OrderBy(r => r.Project, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.StartDate is null ? 1 : 0)
            .ThenBy(r => r.StartDate)
            .ThenBy(r => r.Milestone, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var done = rows.Sum(r => r.TasksDone);
        var total = rows.Sum(r => r.TasksTotal);
        var totals = new MilestoneProgressReportTotals(
            rows.Count,
            rows.Count(r => r.StatusKey == MilestoneProgressFilters.Draft),
            rows.Count(r => r.StatusKey == MilestoneProgressFilters.Active),
            rows.Count(r => r.StatusKey == MilestoneProgressFilters.Complete),
            rows.Count(r => r.StatusKey == MilestoneProgressFilters.Achieved),
            rows.Count(r => r.RunningLate),
            done,
            total,
            Percent(done, total),
            rows.Sum(r => r.HoursLogged));

        var limit = query.PreviewLimit is int asked ? Math.Clamp(asked, 1, MaxPreviewRows) : rows.Count;
        return Result<MilestoneProgressReportResponse>.Success(new MilestoneProgressReportResponse(
            query.From, query.To, timezone, rows.Take(limit).ToList(), rows.Count, projects, totals, now));
    }

    public async Task<Result<ReportFile>> Handle(ExportMilestoneProgressReportQuery query, CancellationToken ct)
    {
        var format = string.IsNullOrWhiteSpace(query.Format) ? "xlsx" : query.Format.Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
            return Result<ReportFile>.Failure("Format must be 'xlsx' or 'csv'.", 400);
        var columns = MilestoneProgressReportColumns.Resolve(query.Columns);
        if (columns is null)
            return Result<ReportFile>.Failure("One or more columns are not part of this report.", 400);

        var report = await Handle(new GetMilestoneProgressReportQuery(
            query.From, query.To, query.ProjectId, query.Search, query.Statuses), ct);
        if (!report.IsSuccess)
            return Result<ReportFile>.Failure(report.Error ?? "Couldn't build the report.", report.StatusCode ?? 400);

        return Result<ReportFile>.Success(format == "csv"
            ? MilestoneProgressReportColumns.Csv(report.Value!, columns)
            : MilestoneProgressReportColumns.Xlsx(report.Value!, columns));
    }

    private static MilestoneProgressReportRow ToRow(
        MilestoneProgressItem item,
        DateOnly today,
        TimeZoneInfo zone,
        IReadOnlyDictionary<Guid, double> minutes,
        IReadOnlyDictionary<Guid, string> names)
    {
        var statusKey = item.Status switch
        {
            SprintStatuses.Active => MilestoneProgressFilters.Active,
            SprintStatuses.Complete => MilestoneProgressFilters.Complete,
            SprintStatuses.Achieved => MilestoneProgressFilters.Achieved,
            _ => MilestoneProgressFilters.Draft,
        };
        var done = item.Tasks.Count(t => t.Complete);
        var overdue = item.Tasks.Count(t => !t.Complete && t.DueDate is DateOnly due && due < today);
        int? daysLeft = statusKey == MilestoneProgressFilters.Active && item.EndDate is DateOnly end
            ? end.DayNumber - today.DayNumber
            : null;

        DateOnly? finishedOn = (item.CompletedAt ?? item.AchievedAt) is DateTimeOffset finished
                               && statusKey is MilestoneProgressFilters.Complete or MilestoneProgressFilters.Achieved
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(finished, zone).DateTime)
            : null;
        string? delivery = finishedOn is DateOnly f && item.EndDate is DateOnly due2
            ? (f <= due2 ? "On time" : "Late")
            : null;

        var taskIds = item.Tasks.Select(t => t.TaskId).ToHashSet();
        var loggedMinutes = taskIds.Sum(id => minutes.GetValueOrDefault(id));

        return new MilestoneProgressReportRow(
            item.SprintId,
            item.ProjectId,
            item.Project,
            item.Name,
            item.StartDate,
            item.EndDate,
            statusKey,
            Label(statusKey),
            done,
            item.Tasks.Count,
            Percent(done, item.Tasks.Count),
            overdue,
            daysLeft,
            daysLeft < 0,
            Math.Round((decimal)loggedMinutes / 60m, 2, MidpointRounding.AwayFromZero),
            finishedOn,
            delivery,
            string.IsNullOrWhiteSpace(item.Goal) ? null : item.Goal.Trim(),
            item.CreatedByEmployeeId is Guid by ? names.GetValueOrDefault(by) : null,
            item.StartedAt is DateTimeOffset started ? AddedAfter(item.TasksAdded, started, taskIds) : null);
    }

    /// <summary>Tasks still in the milestone whose tasks_added entry came after it started.</summary>
    private static int AddedAfter(IReadOnlyList<MilestoneTasksAdded> entries, DateTimeOffset started, IReadOnlySet<Guid> current)
    {
        var added = new HashSet<Guid>();
        foreach (var entry in entries.Where(e => e.OccurredAt > started))
            foreach (var id in TaskIdsOf(entry.DetailsJson))
                if (current.Contains(id))
                    added.Add(id);
        return added.Count;
    }

    /// <summary>The taskIds array of a tasks_added entry; anything malformed reads as none.</summary>
    private static IEnumerable<Guid> TaskIdsOf(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !TryGetIgnoreCase(doc.RootElement, "taskIds", out var ids)
                || ids.ValueKind != JsonValueKind.Array)
                return [];
            return ids.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String && e.TryGetGuid(out _))
                .Select(e => e.GetGuid())
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool TryGetIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string Label(string key) => key switch
    {
        MilestoneProgressFilters.Active => "Active",
        MilestoneProgressFilters.Complete => "Complete",
        MilestoneProgressFilters.Achieved => "Achieved",
        _ => "Draft",
    };

    private static decimal? Percent(int done, int total) =>
        total == 0 ? null : Math.Round(done * 100m / total, 1, MidpointRounding.AwayFromZero);

    private static (string Timezone, TimeZoneInfo Zone) ZoneOf(AttendanceLocalClock clock) => (clock.Timezone, clock.TimeZone);
}
