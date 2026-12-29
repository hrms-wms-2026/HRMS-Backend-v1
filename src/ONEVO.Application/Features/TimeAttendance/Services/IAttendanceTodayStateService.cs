using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Application.Features.TimeAttendance.Schedules;

namespace ONEVO.Application.Features.TimeAttendance.Services;

public interface IAttendanceTodayStateService
{
    Task<Result<AttendanceTodayResponse>> GetTodayAsync(CancellationToken ct = default);

    Task<Result<AttendanceTodayResponse>> GetTodayAsync(
        Guid tenantId, Guid userId, CancellationToken ct = default);

    Task<Result<AttendanceTodayContext>> ResolveContextAsync(CancellationToken ct = default);

    Task<Result<AttendanceTodayContext>> ResolveContextAsync(
        Guid tenantId, Guid userId, CancellationToken ct = default);
}

public sealed record AttendanceTodayContext(
    Employee Employee,
    LegalEntity LegalEntity,
    string Timezone,
    TimeZoneInfo TimeZone,
    DateOnly WorkDate,
    DateTimeOffset UtcNow,
    DateTimeOffset LocalNow,
    AttendanceSchedule Schedule,
    Guid? ExpectedWorkModeId,
    string? ExpectedWorkModeName,
    string ExpectedWorkAreaSource,
    bool SelfRegistersLocation,
    bool AllowsDailyLocationChoice,
    ClockInPolicy? EffectivePolicy,
    string PolicyStatus,
    AllowedClockInMethods AllowedClockInMethods,
    AttendanceLocalDayWindow LocalDayWindow,
    // The employee's effective schedule for WorkDate (their own version, or the legal entity's hours).
    // Break allowance and working days come from here, never from LegalEntity directly.
    EffectiveWorkSchedule WorkSchedule,
    // False when the employee's own work mode needs no clock-in. Read from their assigned mode, not from a one-day
    // work-area change, so a daily change can't switch it.
    bool ClockInRequired = true,
    // The weekdays worked in WorkDate's week, one answer per date. WorkSchedule.WorkingDays answers for WorkDate only.
    IReadOnlySet<int>? WeekDays = null);

public sealed record AttendanceSchedule(
    string Status,
    bool IsWorkingDay,
    TimeOnly? Start,
    TimeOnly? End,
    int? RequiredWorkMinutes);

public sealed record AttendanceLocalDayWindow(DateTimeOffset Start, DateTimeOffset End);
