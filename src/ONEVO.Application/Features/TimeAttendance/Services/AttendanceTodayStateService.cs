using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Services;

public sealed class AttendanceTodayStateService(
    ICurrentUser currentUser,
    IDateTimeProvider dateTime,
    IEmployeeRepository employees,
    ILegalEntityRepository legalEntities,
    IClockInPolicyRepository policies,
    IAttendanceReadRepository attendance,
    IEmployeeAuthorityResolver authority,
    IExpectedWorkAreaResolver expectedWorkAreas,
    IWorkModeRepository workModes,
    IMonitoringToggleResolver toggles,
    IEmployeeWorkScheduleProvider workSchedules,
    ILeaveRequestReadRepository? leaveRequests = null,
    IAttendanceCorrectionRepository? corrections = null,
    IClockInExemptionRepository? exemptions = null)
    : IAttendanceTodayStateService
{
    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;
    public const string ExpectedWorkAreaSourceAttendanceSnapshot = "attendance_record_snapshot";

    public Task<Result<AttendanceTodayContext>> ResolveContextAsync(CancellationToken ct = default)
    {
        if (!currentUser.IsAuthenticated)
            return Task.FromResult(Result<AttendanceTodayContext>.Forbidden());

        return ResolveContextAsync(currentUser.TenantId, currentUser.UserId, ct);
    }

    public async Task<Result<AttendanceTodayContext>> ResolveContextAsync(
        Guid tenantId, Guid userId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
            return Result<AttendanceTodayContext>.Forbidden("Tenant context missing.");

        var employee = await employees.GetDefaultForUserAsync(tenantId, userId, ct);
        if (employee?.LegalEntityId is null)
            return Result<AttendanceTodayContext>.NotFound("Current employee record was not found.");

        var legalEntity = await legalEntities.GetByIdForTenantAsync(
            tenantId, employee.LegalEntityId.Value, ct);
        if (legalEntity is null)
            return Result<AttendanceTodayContext>.NotFound("Legal entity was not found.");

        var utcNow = dateTime.UtcNow;
        // The day after the UTC date covers the legal-entity-local today in every timezone; six more days cover its week.
        var schedules = await workSchedules.LoadAsync(
            tenantId, [employee.Id], DateOnly.FromDateTime(utcNow.UtcDateTime).AddDays(7), ct);
        EffectiveWorkSchedule ScheduleFor(DateOnly date) => schedules.For(employee.Id, legalEntity, date);
        var scheduleResolution = AttendanceScheduleResolver.Resolve(legalEntity, ScheduleFor, utcNow);
        var calendarWorkDate = scheduleResolution.WorkDate;

        // A session clocked in on an earlier day stays the active work day across midnight
        // until it reaches the missing-clock-out threshold. Without this, every read and write
        // below is keyed on the new calendar date, so at 00:00 the open session looked as if it
        // had been clocked out (and could not be clocked out). Past the threshold it is left to
        // the stale prior-day "missing clock-out" attention in GetTodayAsync.
        var carriedOver = await attendance.GetAnyOpenRecordAsync(tenantId, employee.Id, ct);
        var carryOverDate = IsCarriedOverSession(carriedOver, calendarWorkDate, utcNow)
            ? carriedOver!.Date
            : (DateOnly?)null;
        if (carryOverDate is DateOnly sessionDate)
            scheduleResolution = AttendanceScheduleResolver.ResolveForDate(legalEntity, ScheduleFor, sessionDate, utcNow);

        var timezone = scheduleResolution.Timezone;
        var zone = scheduleResolution.TimeZone;
        var workDate = scheduleResolution.WorkDate;
        var localNow = scheduleResolution.LocalNow;
        var schedule = scheduleResolution.Schedule;
        // Breaks taken after midnight still belong to the carried-over session.
        var localDayWindow = carryOverDate is not null
            ? new AttendanceLocalDayWindow(
                GetLocalDayWindow(workDate, zone).Start,
                GetLocalDayWindow(calendarWorkDate, zone).End)
            : GetLocalDayWindow(workDate, zone);

        var expectedAreaResult = await expectedWorkAreas.ResolveAsync(employee, legalEntity, workDate, ct);
        if (!expectedAreaResult.IsSuccess || expectedAreaResult.Value is null)
            return Result<AttendanceTodayContext>.Failure(
                expectedAreaResult.Error ?? "The expected work area could not be resolved.",
                expectedAreaResult.StatusCode ?? 409);

        var expectedArea = expectedAreaResult.Value;
        var policy = await ResolvePolicyAsync(
            tenantId, legalEntity.Id, employee.UserId, workDate, expectedArea.WorkModeId, ct);

        var assignedMode = employee.WorkModeId is Guid assignedModeId
            ? await workModes.GetByIdAsync(tenantId, assignedModeId, ct)
            : null;

        return Result<AttendanceTodayContext>.Success(new AttendanceTodayContext(
            employee,
            legalEntity,
            timezone,
            zone,
            workDate,
            utcNow,
            localNow,
            schedule,
            expectedArea.WorkModeId,
            expectedArea.WorkModeName,
            expectedArea.Source,
            expectedArea.SelfRegistersLocation,
            expectedArea.AllowsDailyLocationChoice,
            policy.Policy,
            policy.Status,
            policy.AllowedMethods,
            localDayWindow,
            ScheduleFor(workDate),
            ClockInRequired: assignedMode?.ClockInRequired ?? true,
            WeekDays: ShiftWeekDays(schedules, employee.Id, legalEntity, workDate)));
    }

    /// <summary>The weekdays worked in the work date's week when it has a temporary shift or one-day change, so an Off
    /// today doesn't read as a week without work. Null otherwise: the work date's own schedule describes the week.</summary>
    private static IReadOnlySet<int>? ShiftWeekDays(
        EmployeeWorkScheduleLookup schedules, Guid employeeId, LegalEntity legalEntity, DateOnly workDate)
    {
        var monday = workDate.AddDays(1 - ExpectedWorkdayCalendar.IsoWeekday(workDate));
        var hasDatedChange = Enumerable.Range(0, 7).Any(offset =>
            schedules.For(employeeId, legalEntity, monday.AddDays(offset)).Kind
                is EffectiveWorkSchedule.KindDay or EffectiveWorkSchedule.KindTemporary);
        return hasDatedChange ? schedules.WeekDays(employeeId, legalEntity, monday) : null;
    }

    /// <summary>True when <paramref name="openRecord"/> is a still-open session from an earlier
    /// calendar day that has not yet reached the missing-clock-out threshold.</summary>
    public static bool IsCarriedOverSession(
        AttendanceRecord? openRecord, DateOnly calendarWorkDate, DateTimeOffset utcNow)
        => openRecord is { ActualStart: DateTimeOffset start, ActualEnd: null }
            && openRecord.Date < calendarWorkDate
            && utcNow - start < AttendanceDayStatusResolver.MissingClockOutThreshold;

    public Task<Result<AttendanceTodayResponse>> GetTodayAsync(CancellationToken ct = default)
    {
        if (!currentUser.IsAuthenticated)
            return Task.FromResult(Result<AttendanceTodayResponse>.Forbidden());

        return GetTodayAsync(currentUser.TenantId, currentUser.UserId, ct);
    }

    public async Task<Result<AttendanceTodayResponse>> GetTodayAsync(
        Guid tenantId, Guid userId, CancellationToken ct = default)
    {
        var contextResult = await ResolveContextAsync(tenantId, userId, ct);
        if (!contextResult.IsSuccess)
            return Result<AttendanceTodayResponse>.Failure(contextResult.Error!, contextResult.StatusCode ?? 400);

        var context = contextResult.Value!;
        var attendanceRecord = await attendance.GetRecordAsync(
            tenantId, context.Employee.Id, context.WorkDate, ct);
        var breakRecords = await attendance.ListBreaksAsync(
            tenantId,
            context.Employee.Id,
            context.LocalDayWindow.Start,
            context.LocalDayWindow.End,
            ct);
        var approvedLeave = leaveRequests is null
            ? []
            : await leaveRequests.ListApprovedCoveringAsync(
                tenantId,
                [context.Employee.Id],
                context.WorkDate,
                context.WorkDate,
                ct);
        var hasApprovedLeave = approvedLeave.Count != 0;
        DateTimeOffset? dayStart = null;
        if (context.Schedule.Start is TimeOnly scheduledStart)
        {
            var local = context.WorkDate.ToDateTime(scheduledStart);
            dayStart = new DateTimeOffset(local, context.TimeZone.GetUtcOffset(local));
        }
        var breakUsage = CalculateBreakUsage(breakRecords, context.LocalDayWindow, context.LocalNow);
        var breakState = ResolveBreakState(
            attendanceRecord,
            breakRecords,
            context.WorkSchedule.BreakMinutes,
            breakUsage);
        // Clock-in switched back on today: they may clock in, but the day itself is still exempt.
        var exemptToday = !context.ClockInRequired
            || (exemptions is not null
                && (await exemptions.LoadAsync(tenantId, [context.Employee.Id], context.WorkDate, context.WorkDate, ct))
                    .IsExempt(context.Employee.Id, context.WorkDate));
        var attendanceState = AttendanceDayStatusResolver.Resolve(
            context.Schedule,
            context.PolicyStatus,
            attendanceRecord,
            hasApprovedLeave,
            breakState.HasOpenBreak,
            context.WorkSchedule.BreakMinutes,
            breakUsage,
            context.LocalNow,
            context.UtcNow,
            clockInRequired: !exemptToday);
        var actions = ResolveActions(
            attendanceRecord,
            context.Schedule,
            context.PolicyStatus,
            breakState,
            context.WorkSchedule.BreakMinutes,
            context.ClockInRequired);
        var shouldHaveClockedIn = attendanceState.ShouldHaveClockedIn;
        // Setup messages are about being able to clock in; they mean nothing to someone who never does.
        var messages = context.ClockInRequired || attendanceRecord?.ActualStart is not null
            ? BuildMessages(context.Schedule, context.PolicyStatus, breakState)
            : [];

        // Today's own row (fetched above by WorkDate) can't reveal a session left open on an
        // earlier day - clock-in/out always write to that day's own row, so a forgotten
        // clock-out from a prior day is otherwise invisible until the employee happens to open
        // that old day's history. Surface it here so it's seen before they clock in again.
        // Looked up by date rather than "most recent open session", so clocking in today does not
        // hide a forgotten clock-out from an earlier day. A session still carried over as today's
        // work day (see ResolveContextAsync) has Date == WorkDate and is not stale.
        var staleOpenRecord = await attendance.GetOldestOpenRecordBeforeAsync(
            tenantId, context.Employee.Id, context.WorkDate, ct);
        var hasStalePriorDay = staleOpenRecord?.ActualStart is not null;
        var effectiveAttentionType = hasStalePriorDay ? "missing_clock_out" : attendanceState.AttentionType;
        var effectiveAttentionLabel = hasStalePriorDay
            ? $"Still shown as clocked in from {staleOpenRecord!.Date:MMM d} — confirm the actual clock-out time"
            : attendanceState.AttentionLabel;
        var effectiveAttentionSeverity = hasStalePriorDay ? "critical" : attendanceState.AttentionSeverity;
        var previousOpenSession = hasStalePriorDay
            ? new AttendancePreviousOpenSession(
                staleOpenRecord!.Date,
                staleOpenRecord.ActualStart!.Value,
                corrections is not null && await corrections.HasPendingForRecordAsync(
                    tenantId, context.Employee.Id, staleOpenRecord.Id, AttendanceCorrection.TypeClockOut, ct))
            : null;
        var attentionWorkDate = hasStalePriorDay ? staleOpenRecord!.Date : (DateOnly?)null;
        var visibility = await authority.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                userId,
                context.LegalEntity.Id,
                AttendanceReadPermission,
                IncludeSelf: true,
                EmployeeAuthorityPurpose.TimeTrackingRead), ct);

        // Once an attendance row exists, its persisted ExpectedWorkModeId/Name is the historical
        // snapshot for the day and takes precedence over today's live resolution, which may have
        // moved on (e.g. a later approval for a different date, or a policy change).
        var effectiveExpectedWorkModeName = attendanceRecord?.ExpectedWorkModeName ?? context.ExpectedWorkModeName;
        var effectiveExpectedWorkAreaSource = attendanceRecord is not null
            ? ExpectedWorkAreaSourceAttendanceSnapshot
            : context.ExpectedWorkAreaSource;

        return Result<AttendanceTodayResponse>.Success(new AttendanceTodayResponse(
            context.Employee.Id,
            context.LegalEntity.Id,
            context.WorkDate,
            context.Timezone,
            context.Schedule.Status,
            context.PolicyStatus,
            context.Schedule.IsWorkingDay,
            IsHoliday: false,
            HolidayName: null,
            context.Schedule.Start?.ToString("HH:mm"),
            context.Schedule.End?.ToString("HH:mm"),
            context.Schedule.RequiredWorkMinutes,
            context.WorkSchedule.BreakMinutes,
            breakUsage,
            breakState.RemainingMinutes,
            breakState.State,
            breakRecords.Select(b => new AttendanceTodayBreakInterval(b.BreakStart, b.BreakEnd)).ToArray(),
            effectiveExpectedWorkModeName?.ToLowerInvariant(),
            attendanceState.Status,
            attendanceRecord?.ActualStart,
            attendanceRecord?.ActualEnd,
            CalculateWorkedMinutes(attendanceRecord, breakUsage, context.LocalNow),
            attendanceRecord?.AttendanceSource,
            actions.CanClockIn,
            actions.CanClockOut,
            actions.CanStartBreak,
            actions.CanEndBreak,
            shouldHaveClockedIn,
            visibility.EmployeeIds.Any(id => id != context.Employee.Id),
            context.AllowedClockInMethods,
            messages,
            attendanceState.StatusLabel,
            effectiveAttentionType,
            effectiveAttentionLabel,
            effectiveAttentionSeverity,
            attendanceState.BreakOverageMinutes,
            attendanceState.IsOverBreakAllowance,
            effectiveExpectedWorkAreaSource,
            attentionWorkDate,
            WorkingDays: (context.WeekDays ?? context.WorkSchedule.WorkingDays).Order().ToArray(),
            PreviousOpenSession: previousOpenSession,
            ClockInRequired: context.ClockInRequired,
            ShiftName: context.WorkSchedule.ShiftName,
            ShiftColour: context.WorkSchedule.ShiftColour,
            TimeOff: approvedLeave.Select(leave => new AttendanceTodayTimeOff(
                leave.StartAt, leave.EndAt, dayStart is { } start && leave.StartAt <= start && leave.EndAt > start)).ToArray()));
    }

    private async Task<PolicyResolution> ResolvePolicyAsync(
        Guid tenantId, Guid legalEntityId, Guid userId, DateOnly workDate,
        Guid? workModeId, CancellationToken ct)
    {
        var active = ClockInPolicyResolver.ResolveActiveFullCompanyPolicies(
            await policies.ListByLegalEntityAsync(tenantId, legalEntityId, includeInactive: false, ct),
            workDate);

        if (active.Count == 0)
            return new PolicyResolution(
                "not_configured",
                null,
                new AllowedClockInMethods(false, false, false, false, false, null));

        if (active.Count > 1)
            return new PolicyResolution(
                "configuration_conflict",
                null,
                new AllowedClockInMethods(false, false, false, false, false, null));

        var methods = await ResolveAllowedMethodsAsync(tenantId, legalEntityId, userId, workModeId, ct);
        return new PolicyResolution("configured", active[0], methods);
    }

    private async Task<AllowedClockInMethods> ResolveAllowedMethodsAsync(
        Guid tenantId, Guid legalEntityId, Guid userId, Guid? workModeId, CancellationToken ct)
    {
        if (workModeId is not Guid id)
            return new AllowedClockInMethods(false, false, false, false, false, null);

        var mode = await workModes.GetByIdAsync(tenantId, id, ct);
        if (mode is null)
            return new AllowedClockInMethods(false, false, false, false, false, null);

        // IMonitoringToggleResolver's two-arg overload resolves by Employee.Id and its null
        // legal-entity two-arg counterpart only resolves an unambiguous single active employee
        // for that user - neither is safe here. Use the three-arg (tenantId, userId,
        // legalEntityId) overload, the documented contract (see
        // MonitoringToggleResolverService.ResolveEmployeeAsync's XML doc), so multi-company
        // users still resolve correctly.
        var locationEnabled = await toggles.IsEnabledAsync(
            tenantId, userId, legalEntityId, MonitoringCapability.WorkLocationVerification, ct);
        var radiusMeters = await toggles.GetAllowedRadiusMetersAsync(tenantId, userId, legalEntityId, ct);

        // A per-employee override (set in the Add Employee wizard) beats whichever mode applies today.
        var photoRequired = await toggles.GetPhotoRequiredOverrideAsync(tenantId, userId, legalEntityId, ct)
            ?? mode.PhotoRequired;

        return new AllowedClockInMethods(
            mode.WebEnabled, mode.TrayEnabled, mode.BiometricEnabled, photoRequired,
            locationEnabled, radiusMeters);
    }

    private static ActionResolution ResolveActions(
        AttendanceRecord? record,
        AttendanceSchedule schedule,
        string policyStatus,
        BreakResolution breakState,
        int? breakAllowance,
        bool clockInRequired)
    {
        var activeSession = record?.ActualStart is not null && record.ActualEnd is null;
        var canClockIn = clockInRequired
            && record?.ActualStart is null
            && schedule.Status == "configured"
            && policyStatus == "configured";
        var canClockOut = activeSession;
        var canStartBreak = activeSession
            && !breakState.HasOpenBreak
            && breakAllowance is not null
            && breakState.RemainingMinutes > 0;
        var canEndBreak = activeSession && breakState.HasOpenBreak;
        return new ActionResolution(canClockIn, canClockOut, canStartBreak, canEndBreak);
    }

    private static BreakResolution ResolveBreakState(
        AttendanceRecord? record,
        IReadOnlyList<BreakRecord> records,
        int? allowance,
        int usedMinutes)
    {
        var hasOpenBreak = records.Any(x => x.BreakEnd is null);
        int? remaining = allowance is null ? null : Math.Max(0, allowance.Value - usedMinutes);
        var state = hasOpenBreak
            ? "active"
            : record?.ActualStart is null
                ? "not_started"
                : "ended";
        return new BreakResolution(
            state,
            remaining,
            hasOpenBreak,
            allowance is int configuredAllowance && usedMinutes > configuredAllowance
                ? usedMinutes - configuredAllowance
                : 0,
            allowance is int configured && usedMinutes > configured);
    }

    private static IReadOnlyList<string> BuildMessages(
        AttendanceSchedule schedule,
        string policyStatus,
        BreakResolution breakState)
    {
        var messages = new List<string>();
        if (schedule.Status != "configured") messages.Add("schedule_not_configured");
        if (policyStatus == "not_configured") messages.Add("clock_in_policy_not_configured");
        if (policyStatus == "configuration_conflict") messages.Add("multiple_active_company_policies");
        if (breakState.RemainingMinutes is null) messages.Add("break_allowance_not_configured");
        else if (breakState.IsOverBreakAllowance) messages.Add("break_allowance_exceeded");
        else if (breakState.RemainingMinutes == 0) messages.Add("break_allowance_used");
        return messages;
    }

    public static int CalculateBreakUsage(
        IReadOnlyList<BreakRecord> records,
        AttendanceLocalDayWindow window,
        DateTimeOffset now)
    {
        var effectiveNow = now < window.End ? now : window.End;
        return records.Sum(record =>
        {
            var start = record.BreakStart < window.Start ? window.Start : record.BreakStart;
            var rawEnd = record.BreakEnd ?? effectiveNow;
            var end = rawEnd > window.End ? window.End : rawEnd;
            if (end <= start) return 0;
            return (int)Math.Max(0, (end - start).TotalMinutes);
        });
    }

    public static int CalculateWorkedMinutes(AttendanceRecord? record, int breakUsedMinutes, DateTimeOffset now)
    {
        if (record?.ActualStart is not DateTimeOffset start || record.ActualEnd is not null)
            return record?.WorkedMinutes ?? 0;

        // Past the missing-clock-out threshold we no longer know how long the employee
        // actually worked, so stop projecting a live elapsed count that would keep growing
        // forever. Fall back to the last persisted value until a correction resolves it.
        if (now - start >= AttendanceDayStatusResolver.MissingClockOutThreshold)
            return record.WorkedMinutes;

        return Math.Max(0, (int)(now - start).TotalMinutes - breakUsedMinutes);
    }

    public static AttendanceLocalDayWindow GetLocalDayWindow(DateOnly date, TimeZoneInfo zone)
    {
        var localStart = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var localEnd = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, zone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, zone);
        return new AttendanceLocalDayWindow(new DateTimeOffset(startUtc), new DateTimeOffset(endUtc));
    }

    /// <summary>
    /// Closes a break left open on an earlier local day (for example the app was closed mid-break)
    /// at the end of the day it started, so it neither blocks today's breaks nor counts as days of break.
    /// </summary>
    public static void CloseStaleBreak(BreakRecord staleBreak, TimeZoneInfo zone, DateTimeOffset now)
    {
        var breakDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(staleBreak.BreakStart, zone).DateTime);
        var dayEnd = GetLocalDayWindow(breakDate, zone).End;
        staleBreak.BreakEnd = dayEnd < now ? dayEnd : now;
    }

    private sealed record PolicyResolution(
        string Status,
        ClockInPolicy? Policy,
        AllowedClockInMethods AllowedMethods);

    private sealed record BreakResolution(
        string State,
        int? RemainingMinutes,
        bool HasOpenBreak,
        int BreakOverageMinutes,
        bool IsOverBreakAllowance);

    private sealed record ActionResolution(bool CanClockIn, bool CanClockOut, bool CanStartBreak, bool CanEndBreak);
}
