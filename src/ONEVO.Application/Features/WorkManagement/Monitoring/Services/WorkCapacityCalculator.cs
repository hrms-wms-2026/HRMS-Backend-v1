using System.Text.Json;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.WorkManagement.Monitoring.Services;

/// <summary>One work schedule's working time: productive hours per working day and which weekdays are working days. For a
/// project it comes from the owning Legal Entity's hours; for a person, from the schedule they work (see
/// <see cref="WorkCapacityCalculator.FromSchedule"/>). Holidays are not considered.</summary>
public sealed record WorkCalendar(decimal DailyHours, IReadOnlySet<DayOfWeek> WorkingDays)
{
    public static WorkCalendar Default { get; } = new(WorkCapacityCalculator.DefaultDailyHours, WorkCapacityCalculator.MondayToFriday);

    /// <summary>Working days from..to, both inclusive; 0 when to is before from.</summary>
    public int WorkingDaysBetween(DateOnly from, DateOnly to) => WorkCapacityCalculator.WorkingDays(from, to, WorkingDays);

    /// <summary>The most hours this many people can produce from..to (inclusive).</summary>
    public decimal Capacity(int people, DateOnly from, DateOnly to) => people * WorkingDaysBetween(from, to) * DailyHours;

    /// <summary>The working day on which this many people, starting on from, would finish the hours at the given
    /// conversion rate (task hours produced per working hour); null when that produces nothing per day.</summary>
    public DateOnly? FinishDate(int people, DateOnly from, decimal hours, decimal rate = 1m)
    {
        var perDay = people * DailyHours * rate;
        if (perDay <= 0 || WorkingDays.Count == 0)
            return null;

        var daysNeeded = Math.Max(1, (int)Math.Ceiling(hours / perDay));
        var day = from;
        for (var counted = 0; ; day = day.AddDays(1))
            if (WorkingDays.Contains(day.DayOfWeek) && ++counted == daysNeeded)
                return day;
    }
}

/// <summary>
/// Pure working-time arithmetic behind the project monitor and the overtime forecasts. A person's capacity over a window
/// follows the schedule in force on each date (<see cref="Capacity(Func{DateOnly, EffectiveWorkSchedule}, DateOnly, DateOnly)"/>),
/// so a schedule change inside the window counts from its date. The project monitor itself (CheckModuleCapacity,
/// ProjectMonitorSnapshotLoader, WorkCalendarResolver) still sizes modules on the owning Legal Entity's calendar
/// (<see cref="FromLegalEntity"/>).
/// </summary>
public static class WorkCapacityCalculator
{
    /// <summary>Used when the Legal Entity has no (valid) work window configured.</summary>
    public const decimal DefaultDailyHours = 8m;

    public static IReadOnlySet<DayOfWeek> MondayToFriday { get; } = new HashSet<DayOfWeek>
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
    };

    /// <summary>End minus start (an end at or before the start wraps past midnight) minus the break.
    /// Falls back to 8h when the window is unset or leaves no time.</summary>
    public static decimal DailyHours(TimeOnly? start, TimeOnly? end, int? breakMinutes)
    {
        if (start is null || end is null)
            return DefaultDailyHours;

        var minutes = (end.Value - start.Value).TotalMinutes - Math.Max(0, breakMinutes ?? 0);
        return minutes <= 0 ? DefaultDailyHours : Math.Round((decimal)minutes / 60m, 2);
    }

    public static int WorkingDays(DateOnly from, DateOnly to, IReadOnlySet<DayOfWeek> workingDays)
    {
        if (to < from)
            return 0;

        var total = to.DayNumber - from.DayNumber + 1;
        var fullWeeks = total / 7;
        var count = fullWeeks * workingDays.Count;
        for (var day = from.AddDays(fullWeeks * 7); day <= to; day = day.AddDays(1))
            if (workingDays.Contains(day.DayOfWeek))
                count++;
        return count;
    }

    /// <summary>Parses the Legal Entity's ISO weekday list ("[1,2,3,4,5]", 1 = Monday ... 7 = Sunday).
    /// Anything unreadable or empty means Monday to Friday.</summary>
    public static IReadOnlySet<DayOfWeek> ParseWorkingDays(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return MondayToFriday;
        try
        {
            var days = (JsonSerializer.Deserialize<int[]>(json) ?? [])
                .Where(n => n is >= 1 and <= 7)
                .Select(n => n == 7 ? DayOfWeek.Sunday : (DayOfWeek)n)
                .ToHashSet();
            return days.Count == 0 ? MondayToFriday : days;
        }
        catch (JsonException)
        {
            return MondayToFriday;
        }
    }

    /// <summary>The Legal Entity's own hours (no entity = <see cref="WorkCalendar.Default"/>).</summary>
    public static WorkCalendar FromLegalEntity(LegalEntity? entity) => entity is null
        ? WorkCalendar.Default
        : FromSchedule(EffectiveWorkSchedule.FromLegalEntity(entity));

    /// <summary>The calendar of one work schedule: default daily hours when start/end are missing or leave no time; working
    /// days outside 1..7 are ignored and none left means Monday to Friday.</summary>
    public static WorkCalendar FromSchedule(EffectiveWorkSchedule schedule)
    {
        var days = schedule.WorkingDays
            .Where(d => d is >= 1 and <= 7)
            .Select(d => d == 7 ? DayOfWeek.Sunday : (DayOfWeek)d)
            .ToHashSet();
        return new WorkCalendar(
            DailyHours(schedule.Start, schedule.End, schedule.BreakMinutes),
            days.Count == 0 ? MondayToFriday : days);
    }

    /// <summary>One person's hours from..to (inclusive): each date counts the daily hours of the schedule in force that
    /// date when it is one of that schedule's working days. 0 when to is before from.</summary>
    public static decimal Capacity(Func<DateOnly, EffectiveWorkSchedule> scheduleFor, DateOnly from, DateOnly to)
    {
        var total = 0m;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var calendar = FromSchedule(scheduleFor(day));
            if (calendar.WorkingDays.Contains(day.DayOfWeek))
                total += calendar.DailyHours;
        }
        return total;
    }
}
