using System.Text.Json;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Services;

/// <summary>
/// Resolves the legal-entity-local schedule without any persistence dependency. Both the
/// authenticated Today state and batch employee-list warning reads use this evaluator so that
/// working-day, timezone, and scheduled-start semantics cannot drift apart.
/// </summary>
public static class AttendanceScheduleResolver
{
    public static AttendanceScheduleResolution Resolve(LegalEntity legalEntity, DateTimeOffset utcNow)
    {
        var configuredTimezone = !string.IsNullOrWhiteSpace(legalEntity.Timezone);
        var timezone = configuredTimezone ? legalEntity.Timezone! : "UTC";
        var timezoneResolved = TryFindTimezone(timezone, out var zone);
        var localNow = TimeZoneInfo.ConvertTime(utcNow, zone);
        var workDate = DateOnly.FromDateTime(localNow.DateTime);
        var configuredStart = legalEntity.WorkStartTime;
        var configuredEnd = legalEntity.WorkEndTime;
        var scheduleConfigured = configuredTimezone
            && timezoneResolved
            && configuredStart is not null
            && configuredEnd is not null
            && configuredStart.Value < configuredEnd.Value;

        if (!scheduleConfigured)
        {
            return new AttendanceScheduleResolution(
                timezone,
                zone,
                localNow,
                workDate,
                new AttendanceSchedule("not_configured", false, null, null, null));
        }

        var start = configuredStart!.Value;
        var end = configuredEnd!.Value;
        var isWorkingDay = ParseWorkingDays(legalEntity.StandardWorkingDays)
            .Contains(ToIsoDay(localNow.DayOfWeek));

        return new AttendanceScheduleResolution(
            timezone,
            zone,
            localNow,
            workDate,
            new AttendanceSchedule(
                "configured",
                isWorkingDay,
                start,
                end,
                RequiredWorkMinutes(start, end, legalEntity.BreakDurationMinutes)));
    }

    public static AttendanceScheduleResolution ResolveForDate(
        LegalEntity legalEntity, DateOnly workDate, DateTimeOffset utcNow)
    {
        var configuredTimezone = !string.IsNullOrWhiteSpace(legalEntity.Timezone);
        var timezone = configuredTimezone ? legalEntity.Timezone! : "UTC";
        TryFindTimezone(timezone, out var zone);
        var localNow = TimeZoneInfo.ConvertTime(utcNow, zone);
        var configuredStart = legalEntity.WorkStartTime;
        var configuredEnd = legalEntity.WorkEndTime;

        var schedule = !IsScheduleConfigured(legalEntity)
            ? new AttendanceSchedule("not_configured", false, null, null, null)
            : new AttendanceSchedule(
                "configured",
                ParseWorkingDays(legalEntity.StandardWorkingDays)
                    .Contains(workDate.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)workDate.DayOfWeek),
                configuredStart,
                configuredEnd,
                RequiredWorkMinutes(configuredStart!.Value, configuredEnd!.Value, legalEntity.BreakDurationMinutes));

        return new AttendanceScheduleResolution(timezone, zone, localNow, workDate, schedule);
    }

    /// <summary>The time to work in a day: the shift from start to end less the legal entity's break allowance,
    /// because breaks are not counted as worked time. The break is clamped to the shift, so it is never negative.</summary>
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
        !string.IsNullOrWhiteSpace(legalEntity.Timezone)
        && TryFindTimezone(legalEntity.Timezone!, out _)
        && legalEntity.WorkStartTime is not null
        && legalEntity.WorkEndTime is not null
        && legalEntity.WorkStartTime.Value < legalEntity.WorkEndTime.Value;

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

public sealed record AttendanceScheduleResolution(
    string Timezone,
    TimeZoneInfo TimeZone,
    DateTimeOffset LocalNow,
    DateOnly WorkDate,
    AttendanceSchedule Schedule);
