using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Leadership.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.Services;
using ONEVO.Application.Features.WorkManagement.WeeklyProgress.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.WorkManagement.Leadership.Services;

/// <summary>What the led-progress/time endpoints compute from: the window and every person's blocks / sessions on the led
/// scope's tasks. People is empty when the caller leads nothing, a filter is outside the scope or nobody has time.</summary>
public sealed record LedTimeInputs(LedPeriod Period, LedDueWindow Window, DateOnly Today, DateTimeOffset Now, bool PlannerEnabled,
    IReadOnlyList<LedTimePerson> People, IReadOnlyDictionary<Guid, TeamTaskRow> Tasks);

/// <summary>Shared loading of led-progress/time and led-progress/time/unscheduled. The window comes from today's UTC date, the
/// filters only narrow the led scope; time figures cover the blocks and sessions on the scope's tasks (any depth, meetings
/// excluded); people = assignees of those tasks plus anyone with blocks or sessions on them. Every source is read once.</summary>
public sealed class LedTimeInputsLoader(
    IDateTimeProvider clock,
    IEmployeeRepository employees,
    IWorkLeadershipService leadership,
    ITeamTimeReadRepository teamTime,
    ILegalEntityRepository legalEntities,
    ICalendarEventRepository calendarEvents,
    ILeaveRequestReadRepository leaveRequests,
    PlannerOptions plannerOptions,
    IEmployeeWorkScheduleProvider workSchedules)
{
    public async Task<LedTimeInputs> LoadAsync(Guid tenantId, Guid userId, string? periodText, Guid? projectId, Guid? objectiveId,
        bool includeExpected, CancellationToken ct)
    {
        var period = LedProgressQueryOptions.Parse(periodText, LedProgressPeriod.WindowedPeriods, LedPeriod.Week);
        var now = clock.UtcNow;
        var today = LedProgressPeriod.UtcToday(now);
        var window = LedProgressPeriod.Window(period, today)!;
        var plannerEnabled = plannerOptions.Enabled;
        var empty = new LedTimeInputs(period, window, today, now, plannerEnabled, [], new Dictionary<Guid, TeamTaskRow>());

        var caller = await employees.GetDefaultForUserAsync(tenantId, userId, ct);
        if (caller?.LegalEntityId is not Guid legalEntityId)
            return empty;

        var scope = await leadership.ResolveLedScopeAsync(tenantId, caller.Id, legalEntityId, ct);
        var objectiveIds = LedScopeFilter.Resolve(scope, projectId, objectiveId);
        if (objectiveIds.Count == 0)
            return empty;

        // Every person's local days of the previous and current windows, whatever their zone (UTC-12 .. UTC+14).
        var (prevFrom, _) = LedTimeProgressCalculator.PreviousSameElapsed(period, window.From, today);
        var rangeStart = new DateTimeOffset(prevFrom.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(-14);
        var rangeEnd = new DateTimeOffset(window.To.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddHours(12);

        var blocks = plannerEnabled ? await teamTime.ListBlocksForTasksAsync(tenantId, objectiveIds, rangeStart, rangeEnd, ct) : [];
        var sessions = await teamTime.ListSessionsForTasksAsync(tenantId, objectiveIds, rangeStart, rangeEnd, ct);
        var assignees = await teamTime.ListAssigneesForTasksAsync(tenantId, objectiveIds, ct);
        var personIds = assignees.Concat(blocks.Select(b => b.EmployeeId)).Concat(sessions.Select(s => s.EmployeeId)).Distinct().ToList();
        if (personIds.Count == 0)
            return empty;

        var people = await teamTime.GetPeopleAsync(tenantId, personIds, ct);
        var zones = await teamTime.GetTimezonesAsync(tenantId, personIds, ct);
        var tasks = await teamTime.GetTasksAsync(tenantId, sessions.Select(s => s.TaskId).Distinct().ToList(), ct);
        var expected = includeExpected ? await ExpectedMinutesAsync(tenantId, personIds, window, ct) : new Dictionary<Guid, int?>();

        var blocksBy = blocks.ToLookup(b => b.EmployeeId);
        var sessionsBy = sessions.ToLookup(s => s.EmployeeId);
        var inputs = personIds.Select(id => new LedTimePerson(
            id,
            people.GetValueOrDefault(id)?.DisplayName ?? "Unknown",
            TimeZoneInfo.TryFindSystemTimeZoneById(zones.GetValueOrDefault(id) ?? "UTC", out var zone) ? zone : TimeZoneInfo.Utc,
            expected.GetValueOrDefault(id),
            blocksBy[id].Select(b => new AttributionBlock(b.TaskId, b.Start, b.End)).ToList(),
            sessionsBy[id].Select(s => new AttributionSession(s.TaskId, s.ClockIn, s.ClockOut)).ToList())).ToList();

        return empty with { People = inputs, Tasks = tasks };
    }

    /// <summary>Capacity per person for the whole window: on each date the working weekdays and hours of the schedule in force
    /// that day (their own version, or their legal entity's hours), holidays, hire and termination, less approved leave (the
    /// Weekly Work Progress sources). Missing = no working hours. Every person's schedule is read once.</summary>
    private async Task<Dictionary<Guid, int?>> ExpectedMinutesAsync(Guid tenantId, IReadOnlyCollection<Guid> personIds,
        LedDueWindow window, CancellationToken ct)
    {
        var rows = await employees.ListByIdsAsync(tenantId, personIds, ct);
        var entities = new Dictionary<Guid, LegalEntity?>();
        foreach (var entityId in rows.Values.Select(e => e.LegalEntityId).OfType<Guid>().Distinct())
            entities[entityId] = await legalEntities.GetByIdForTenantAsync(tenantId, entityId, ct);
        var holidays = (await calendarEvents.ListHolidayDatesAsync(tenantId, window.From, window.To, ct)).ToHashSet();
        var leaves = (await leaveRequests.ListApprovedCoveringAsync(tenantId, personIds, window.From, window.To, ct))
            .ToLookup(l => l.EmployeeId);
        var schedules = await workSchedules.LoadAsync(tenantId, rows.Keys.ToList(), window.To, ct);

        var result = new Dictionary<Guid, int?>();
        foreach (var (id, employee) in rows)
        {
            var entity = employee.LegalEntityId is Guid entityId ? entities.GetValueOrDefault(entityId) : null;
            if (entity is null || !TimeZoneInfo.TryFindSystemTimeZoneById(entity.Timezone ?? string.Empty, out var zone))
            {
                result[id] = null;
                continue;
            }
            (IReadOnlySet<int> WorkingWeekdays, TimeOnly Start, TimeOnly End)? WindowOn(DateOnly date)
            {
                var schedule = schedules.For(id, entity, date);
                return AttendanceScheduleResolver.IsScheduleConfigured(entity, schedule)
                    ? (schedule.WorkingDays, schedule.Start!.Value, schedule.End!.Value)
                    : null;
            }
            var leaveHours = LeaveWorkWindow.HoursByDate(leaves[id], window.From, window.To, zone,
                date => WindowOn(date) is { } w ? (w.Start, w.End) : ((TimeOnly?, TimeOnly?))(null, null));
            result[id] = LedTimeProgressCalculator.ExpectedMinutes(
                WindowOn, EffectiveWorkSchedule.HolidaysOff(holidays, date => schedules.For(id, entity, date)), window.From, window.To, employee.HireDate, employee.TerminationDate, leaveHours);
        }
        return result;
    }
}
