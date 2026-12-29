using MediatR;
using Microsoft.Extensions.Options;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.Calendar.Services;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner;
using ONEVO.Application.Features.WorkManagement.Planner.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Planner.Services;
using ONEVO.Application.Features.WorkManagement.WeeklyProgress.DTOs;
using ONEVO.Application.Features.WorkManagement.WeeklyProgress.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.WeeklyProgress.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Application.Features.WorkManagement.WeeklyProgress.Queries.GetMyWeeklyWorkProgress;

/// <summary>
/// Weekly Work Progress (2026-10-28 design, sections 5-8). Loads every source once for 14 days (the week before and the
/// requested week, in the employee's zone) and computes both weeks with <see cref="WeeklyWorkProgressCalculator"/>.
/// </summary>
public sealed class GetMyWeeklyWorkProgressQueryHandler(
    ICurrentUser currentUser,
    ICallerIdentityResolver identity,
    IEmployeeRepository employees,
    ILegalEntityRepository legalEntities,
    ICalendarTimezoneResolver timezones,
    IPlannerRepository planner,
    IMeetingRepository meetings,
    IAttendanceReadRepository attendance,
    ICalendarEventRepository calendarEvents,
    ILeaveRequestReadRepository leaveRequests,
    IWeeklyWorkProgressReadRepository weekly,
    IOptions<PlannerOptions> plannerOptions,
    IDateTimeProvider clock,
    IEmployeeWorkScheduleProvider workSchedules)
    : IRequestHandler<GetMyWeeklyWorkProgressQuery, Result<WeeklyWorkProgressResponse>>
{
    public const int MaxWeeksBack = 52;
    private const string NotFoundMessage = "Current employee record was not found.";

    public async Task<Result<WeeklyWorkProgressResponse>> Handle(GetMyWeeklyWorkProgressQuery query, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        if (await identity.ResolveCallerEmployeeIdAsync(tenantId, currentUser.UserId, ct) is not Guid employeeId)
            return Result<WeeklyWorkProgressResponse>.NotFound(NotFoundMessage);
        var employee = await employees.GetByIdAsync(tenantId, employeeId, ct);
        if (employee is null)
            return Result<WeeklyWorkProgressResponse>.NotFound(NotFoundMessage);

        var zoneId = await timezones.ResolveForUserAsync(tenantId, employee.UserId, ct);
        // A zone id this machine does not know falls back to UTC, as the planner does.
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var zone))
            (zoneId, zone) = ("UTC", TimeZoneInfo.Utc);
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var currentMonday = MondayOf(today);

        var weekStart = query.WeekStart ?? currentMonday;
        if (weekStart.DayOfWeek != DayOfWeek.Monday || weekStart > currentMonday || weekStart < currentMonday.AddDays(-7 * MaxWeeksBack))
            return Result<WeeklyWorkProgressResponse>.UnprocessableEntity(
                $"weekStart must be a Monday between {currentMonday.AddDays(-7 * MaxWeeksBack):yyyy-MM-dd} and {currentMonday:yyyy-MM-dd}.");

        var lastWeekStart = weekStart.AddDays(-7);
        var weekEnd = weekStart.AddDays(6);
        var (rangeStart, _) = PlannerActuals.DayBounds(lastWeekStart, zone);
        var (thisWeekStartUtc, _) = PlannerActuals.DayBounds(weekStart, zone);
        var (rangeEnd, _) = PlannerActuals.DayBounds(weekStart.AddDays(7), zone);

        var legalEntity = employee.LegalEntityId is Guid entityId
            ? await legalEntities.GetByIdForTenantAsync(tenantId, entityId, ct)
            : null;
        // Each date follows the schedule in force that day (the employee's own version, or the legal entity's hours); one read
        // for both weeks. The reported schedule (axis days, daily hours) is the one in force today, or on the week's last day
        // for a past week.
        var schedules = await workSchedules.LoadAsync(tenantId, [employeeId], weekEnd, ct);
        var byDate = new Dictionary<DateOnly, WeeklyDaySchedule>();
        WeeklyDaySchedule ScheduleOn(DateOnly date)
        {
            if (byDate.TryGetValue(date, out var known))
                return known;
            var effective = schedules.For(employeeId, legalEntity, date);
            return byDate[date] = legalEntity is not null && AttendanceScheduleResolver.IsScheduleConfigured(legalEntity, effective)
                ? new WeeklyDaySchedule(effective.WorkingDays, effective.Start, effective.End, Math.Max(0, effective.BreakMinutes ?? 0))
                : new WeeklyDaySchedule(new HashSet<int>(), null, null, 0);
        }
        var shownOn = today < weekEnd ? today : weekEnd;
        var shown = ScheduleOn(shownOn);
        var schedule = Schedule(legalEntity, schedules.WeekDays(employeeId, legalEntity, weekStart), shown);

        var blocks = await planner.ListBlocksAsync(tenantId, employeeId, rangeStart, rangeEnd, ct);
        var sessions = await planner.ListSessionsAsync(tenantId, employeeId, rangeStart, rangeEnd, ct);
        var dayMeetings = await meetings.ListEmployeeDayMeetingsAsync(tenantId, employeeId, rangeStart, rangeEnd, ct);
        var (records, _) = await attendance.ListRecordsAsync(tenantId, [employeeId], lastWeekStart, weekEnd, 0, 31, ct);
        var holidays = EffectiveWorkSchedule.HolidaysOff(
            await calendarEvents.ListHolidayDatesAsync(tenantId, lastWeekStart, weekEnd, ct),
            date => schedules.For(employeeId, legalEntity, date));
        var leaves = await leaveRequests.ListApprovedCoveringAsync(tenantId, [employeeId], lastWeekStart, weekEnd, ct);
        var weights = await weekly.ListWeekTaskWeightsAsync(tenantId, employeeId, weekStart, weekEnd, thisWeekStartUtc, rangeEnd, ct);

        var leaveHours = LeaveWorkWindow.HoursByDate(leaves.Where(l => l.EmployeeId == employeeId), lastWeekStart, weekEnd, zone,
            date => (ScheduleOn(date).WorkStart, ScheduleOn(date).WorkEnd));
        WeeklyWorkProgressInput Input(DateOnly start) => new(
            start, zone, now, shown.WorkingWeekdays, shown.WorkStart, shown.WorkEnd, holidays, employee.HireDate, employee.TerminationDate, leaveHours,
            blocks.Select(b => (b.StartAt, b.EndAt)).ToList(),
            dayMeetings.Select(m => new WeeklyMeetingInterval(m.StartAt, m.EndAt, m.IsAllDay, m.Declined, m.Cancelled)).ToList(),
            sessions.Select(s => (s.ClockInAt, s.ClockOutAt)).ToList(),
            records.Where(r => r.EmployeeId == employeeId)
                .Select(r => new WeeklyAttendanceDay(r.Date, r.ActualStart, r.ActualEnd, r.WorkedMinutes, r.BreakMinutes)).ToList(),
            shown.BreakMinutes, ScheduleOn);

        return Result<WeeklyWorkProgressResponse>.Success(new WeeklyWorkProgressResponse(
            weekStart, weekEnd, today, zoneId, plannerOptions.Value.Enabled,
            WeeklyWorkProgressCalculator.Compute(Input(weekStart)),
            WeeklyWorkProgressCalculator.Compute(Input(lastWeekStart)),
            TaskWeights(weights), schedule));
    }

    /// <summary>The schedule's working days in week order from the legal entity's first day (kept even when no work times
    /// are set), and the day's full minutes.</summary>
    private static WeeklyWorkScheduleDto Schedule(LegalEntity? legalEntity, IReadOnlySet<int> workingDays, WeeklyDaySchedule day)
    {
        var firstDay = legalEntity?.FirstDayOfWeek is >= 1 and <= 7 ? legalEntity.FirstDayOfWeek : 1;
        var days = workingDays
            .Where(d => d is >= 1 and <= 7)
            .OrderBy(d => (d - firstDay + 7) % 7)
            .ToList();
        var daily = WeeklyWorkProgressCalculator.DailyMinutes(day.WorkStart, day.WorkEnd, day.BreakMinutes);
        return new WeeklyWorkScheduleDto(daily > 0, daily, day.BreakMinutes, firstDay, days);
    }

    private static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    private static WeekTaskWeightsDto TaskWeights(IReadOnlyList<WeekTaskWeight> weights)
    {
        decimal Sum(string category) => weights.Where(w => w.Category == category).Sum(w => w.EstimatedHours ?? 0m);
        return new WeekTaskWeightsDto(
            Sum(TaskStatusCategories.Done), Sum(TaskStatusCategories.Active), Sum(TaskStatusCategories.NotStarted),
            weights.Count(w => w.EstimatedHours is null));
    }
}
