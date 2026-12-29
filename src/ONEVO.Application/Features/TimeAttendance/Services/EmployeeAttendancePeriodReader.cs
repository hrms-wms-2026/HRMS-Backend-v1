using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Alerts;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;

namespace ONEVO.Application.Features.TimeAttendance.Services;

public sealed class EmployeeAttendancePeriodReader(
    IAttendanceReadRepository attendance,
    ILeaveRequestReadRepository leaveRequests,
    ILegalEntityRepository legalEntities,
    IDateTimeProvider clock,
    IEmployeeRepository employees,
    ICalendarEventRepository calendarEvents,
    IEmployeeWorkScheduleProvider workSchedules,
    IAttendanceAlertResolutionLookup? alertResolutions = null,
    IEmployeeClockInPolicyResolver? policies = null,
    IClockInExemptionRepository? exemptions = null) : IEmployeeAttendancePeriodReader
{
    // A 366-day period has at most 366 attendance rows.
    private const int MaxRecords = 400;

    public async Task<AttendancePeriodData> LoadAsync(
        Guid tenantId, Guid employeeId, Guid? legalEntityId, EmployeePeriod period, CancellationToken ct = default)
    {
        var (records, _) = await attendance.ListRecordsAsync(
            tenantId, [employeeId], period.From, period.To, 0, MaxRecords, ct);

        var legalEntity = legalEntityId is Guid entityId
            ? await legalEntities.GetByIdForTenantAsync(tenantId, entityId, ct)
            : null;
        var timezone = AttendancePeriodCalculator.ResolveTimezone(
            legalEntity?.Timezone ?? records.FirstOrDefault()?.ScheduleTimezone);
        var now = clock.UtcNow;

        var rangeStart = AttendanceTodayStateService.GetLocalDayWindow(period.From, timezone).Start;
        var rangeEnd = AttendanceTodayStateService.GetLocalDayWindow(period.To, timezone).End;
        var breaks = await attendance.ListBreaksAsync(tenantId, employeeId, rangeStart, rangeEnd, ct);

        // Same rule the history rows use: computed from break records when any exist, otherwise
        // the persisted per-day BreakMinutes.
        var breakMinutesByDate = new Dictionary<DateOnly, int>();
        foreach (var record in records)
        {
            var window = AttendanceTodayStateService.GetLocalDayWindow(record.Date, timezone);
            breakMinutesByDate[record.Date] = breaks.Count > 0
                ? AttendanceTodayStateService.CalculateBreakUsage(breaks, window, now)
                : record.BreakMinutes;
        }

        var leaves = await leaveRequests.ListApprovedCoveringAsync(tenantId, [employeeId], period.From, period.To, ct);
        var partlyCancelled = await leaveRequests.ListPartiallyCancelledCoveringAsync(tenantId, [employeeId], period.From, period.To, ct);

        var employee = await employees.GetByIdAsync(tenantId, employeeId, ct);
        var holidays = (await calendarEvents.ListHolidayDatesAsync(tenantId, period.From, period.To, ct)).ToHashSet();
        // Each date uses the schedule in effect on that date (the employee's own version or the legal
        // entity's hours), so a period crossing a schedule change counts both versions.
        var schedules = await workSchedules.LoadAsync(tenantId, [employeeId], period.To, ct);
        EffectiveWorkSchedule ScheduleOn(DateOnly date) => schedules.For(employeeId, legalEntity, date);

        // No legal entity, or a schedule without working hours/timezone: clock-in treats the day as
        // non-working, so nothing is "expected" - otherwise every such employee floods with absences.
        var workdays = ExpectedWorkdayCalendar.Build(
            d => legalEntity is not null && ScheduleOn(d) is var s
                && AttendanceScheduleResolver.IsScheduleConfigured(legalEntity, s)
                && s.IsWorkingOn(d),
            EffectiveWorkSchedule.HolidaysOff(holidays, ScheduleOn), period.From, period.To,
            employee?.HireDate ?? period.From, employee?.TerminationDate, clock.Today);

        // Days a reviewer excused (or converted to leave) as an attendance alert stop counting (plan E1).
        var excused = alertResolutions is null ? null
            : await alertResolutions.ExcusedDatesAsync(tenantId, employeeId, period.From, period.To, ct);

        // The clock-in policy's first deduction row is the late/early threshold (0 = any lateness, as before).
        var threshold = policies is not null && legalEntityId is Guid policyEntityId
            ? ClockInPolicyRules.ThresholdMinutes(await policies.ResolveAsync(tenantId, employeeId, policyEntityId, period.To, ct))
            : 0;

        var exempt = exemptions is null
            ? ClockInExemptionLookup.Empty
            : await exemptions.LoadAsync(tenantId, [employeeId], period.From, period.To, ct);

        return new AttendancePeriodData(
            records, timezone, now, clock.Today, ScheduleOn(period.To).BreakMinutes,
            breakMinutesByDate, leaves, rangeStart, rangeEnd, workdays, excused, threshold,
            BreakAllowanceForDate: d => ScheduleOn(d).BreakMinutes,
            ClockInExemptOn: d => exempt.IsExempt(employeeId, d),
            PartlyCancelledLeaves: partlyCancelled);
    }
}
