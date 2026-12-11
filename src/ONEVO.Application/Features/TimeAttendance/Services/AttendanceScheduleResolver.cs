using System.Text.Json;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Services;

/// <summary>
/// Resolves the legal-entity-local schedule without any persistence dependency. Both the
/// authenticated Today state and batch employee-list warning reads use this evaluator so that
/// working-day, timezone, and scheduled-start semantics cannot drift apart.
/// </summary>
public static class AttendanceScheduleResolver
{
    public static AttendanceScheduleResolution Resolve(LegalEntity legalEntity, DateTimeOffset utcNow) =>
        Resolve(legalEntity, _ => EffectiveWorkSchedule.FromLegalEntity(legalEntity), utcNow);

    public static AttendanceScheduleResolution Resolve(
        LegalEntity legalEntity, Func<DateOnly, EffectiveWorkSchedule> scheduleFor, DateTimeOffset utcNow)
    {
        var configuredTimezone = !string.IsNullOrWhiteSpace(legalEntity.Timezone);
        var timezone = configuredTimezone ? legalEntity.Timezone! : "UTC";
        TryFindTimezone(timezone, out var zone);
        var localNow = TimeZoneInfo.ConvertTime(utcNow, zone);
        var workDate = DateOnly.FromDateTime(localNow.DateTime);
        var schedule = BuildSchedule(legalEntity, scheduleFor(workDate), workDate);
        return new AttendanceScheduleResolution(timezone, zone, localNow, workDate, schedule);
    }

    /// <summary>The legal entity's local clock only (timezone, local now, local work date). For readers that
    /// need "today" or a day window but no working hours, so they don't load anyone's schedule.</summary>
    public static AttendanceLocalClock LocalClock(LegalEntity legalEntity, DateTimeOffset utcNow)
    {
        var timezone = !string.IsNullOrWhiteSpace(legalEntity.Timezone) ? legalEntity.Timezone! : "UTC";
        TryFindTimezone(timezone, out var zone);
        var localNow = TimeZoneInfo.ConvertTime(utcNow, zone);
        return new AttendanceLocalClock(timezone, zone, localNow, DateOnly.FromDateTime(localNow.DateTime));
    }

    public static AttendanceScheduleResolution ResolveForDate(
        LegalEntity legalEntity, DateOnly workDate, DateTimeOffset utcNow) =>
        ResolveForDate(legalEntity, _ => EffectiveWorkSchedule.FromLegalEntity(legalEntity), workDate, utcNow);

    public static AttendanceScheduleResolution ResolveForDate(
        LegalEntity legalEntity,
        Func<DateOnly, EffectiveWorkSchedule> scheduleFor,
        DateOnly workDate,
        DateTimeOffset utcNow)
    {
        var configuredTimezone = !string.IsNullOrWhiteSpace(legalEntity.Timezone);
        var timezone = configuredTimezone ? legalEntity.Timezone! : "UTC";
        TryFindTimezone(timezone, out var zone);
        var localNow = TimeZoneInfo.ConvertTime(utcNow, zone);
        var schedule = BuildSchedule(legalEntity, scheduleFor(workDate), workDate);
        return new AttendanceScheduleResolution(timezone, zone, localNow, workDate, schedule);
    }

    private static AttendanceSchedule BuildSchedule(
        LegalEntity legalEntity, EffectiveWorkSchedule effective, DateOnly workDate)
    {
        if (!IsScheduleConfigured(legalEntity, effective))
            return new AttendanceSchedule("not_configured", false, null, null, null);

        var start = effective.Start!.Value;
        var end = effective.End!.Value;
        return new AttendanceSchedule(
            "configured",
            effective.WorkingDays.Contains(ToIsoDay(workDate.DayOfWeek)),
            start,
            end,
            RequiredWorkMinutes(start, end, effective.BreakMinutes));
    }

    /// <summary>The time to work in a day: the shift from start to end less the break allowance, because breaks
    /// are not counted as worked time. The break is clamped to the shift, so it is never negative.</summary>
    public static int RequiredWorkMinutes(TimeOnly start, TimeOnly end, int? breakDurationMinutes)
    {
        var shiftMinutes = (int)(end.ToTimeSpan() - start.ToTimeSpan()).TotalMinutes;
        return shiftMinutes - Math.Clamp(breakDurationMinutes ?? 0, 0, Math.Max(0, shiftMinutes));
    }

    public static bool ShouldHaveClockedIn(
        AttendanceSchedule schedule,
        DateTimeOffset? actualStart,
        DateTimeOffset localNow)
    {
        var isAtOrAfterScheduledStart = schedule.Start is TimeOnly scheduledStart
            && localNow.TimeOfDay >= scheduledStart.ToTimeSpan();
        return schedule.IsWorkingDay
            && schedule.Status == "configured"
            && isAtOrAfterScheduledStart
            && actualStart is null;
    }

    /// <summary>Same rule clock-in uses: timezone set and resolvable, start and end set, start &lt; end.
    /// When false, clock-in treats every day as a non-working day - the Overview must too.</summary>
    public static bool IsScheduleConfigured(LegalEntity legalEntity) =>
        IsScheduleConfigured(legalEntity, EffectiveWorkSchedule.FromLegalEntity(legalEntity));

    /// <summary>Timezone rule comes from the legal entity, the time rule from the given schedule.</summary>
    public static bool IsScheduleConfigured(LegalEntity legalEntity, EffectiveWorkSchedule schedule) =>
        !string.IsNullOrWhiteSpace(legalEntity.Timezone)
        && TryFindTimezone(legalEntity.Timezone!, out _)
        && schedule.Start is not null
        && schedule.End is not null
        && schedule.Start.Value < schedule.End.Value;

    private static bool TryFindTimezone(string timezone, out TimeZoneInfo zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
            return true;
        }
        catch
        {
            // Keep local-date derivation deterministic while failing closed for schedule use when
            // the configured legal-entity identifier cannot be resolved on this host.
            zone = TimeZoneInfo.Utc;
            return false;
        }
    }

    public static HashSet<int> ParseWorkingDays(string? json)
    {
        try
        {
            var values = JsonSerializer.Deserialize<HashSet<int>>(json ?? string.Empty);
            return values is { Count: > 0 } ? values : [1, 2, 3, 4, 5];
        }
        catch
        {
            return [1, 2, 3, 4, 5];
        }
    }

    private static int ToIsoDay(DayOfWeek day) => day == DayOfWeek.Sunday ? 7 : (int)day;
}

public sealed record AttendanceLocalClock(
    string Timezone,
    TimeZoneInfo TimeZone,
    DateTimeOffset LocalNow,
    DateOnly WorkDate);

public sealed record AttendanceScheduleResolution(
    string Timezone,
    TimeZoneInfo TimeZone,
    DateTimeOffset LocalNow,
    DateOnly WorkDate,
    AttendanceSchedule Schedule);
