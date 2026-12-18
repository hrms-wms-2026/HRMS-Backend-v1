using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.WorkManagement.Monitoring.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement.Monitoring;

public class WorkCapacityCalculatorTests
{
    private static TimeOnly T(int hour, int minute = 0) => new(hour, minute);

    [Fact]
    public void DailyHours_StartToEnd() => Assert.Equal(8m, WorkCapacityCalculator.DailyHours(T(9), T(17), null));

    [Fact]
    public void DailyHours_SubtractsBreak() => Assert.Equal(8m, WorkCapacityCalculator.DailyHours(T(9), T(18), 60));

    [Fact]
    public void DailyHours_OvernightWindowWraps() => Assert.Equal(8m, WorkCapacityCalculator.DailyHours(T(22), T(6), 0));

    [Fact]
    public void DailyHours_HalfHours() => Assert.Equal(7.5m, WorkCapacityCalculator.DailyHours(T(9), T(17), 30));

    [Fact]
    public void DailyHours_UnsetWindow_FallsBackToEight() => Assert.Equal(8m, WorkCapacityCalculator.DailyHours(null, T(17), 0));

    [Fact]
    public void DailyHours_BreakLongerThanWindow_FallsBackToEight() => Assert.Equal(8m, WorkCapacityCalculator.DailyHours(T(9), T(9, 30), 60));

    [Fact]
    public void WorkingDays_TwoWorkWeeks_IsTen()
        => Assert.Equal(10, WorkCapacityCalculator.WorkingDays(new DateOnly(2026, 9, 28), new DateOnly(2026, 10, 9), WorkCalendar.Default.WorkingDays));

    [Fact]
    public void WorkingDays_SameDay_IsOneOnAWorkday()
        => Assert.Equal(1, WorkCapacityCalculator.WorkingDays(new DateOnly(2026, 10, 5), new DateOnly(2026, 10, 5), WorkCalendar.Default.WorkingDays));

    [Fact]
    public void WorkingDays_EndBeforeStart_IsZero()
        => Assert.Equal(0, WorkCapacityCalculator.WorkingDays(new DateOnly(2026, 10, 9), new DateOnly(2026, 10, 5), WorkCalendar.Default.WorkingDays));

    [Fact]
    public void ParseWorkingDays_IsoNumbers_IncludeSaturdayAndSunday()
    {
        var days = WorkCapacityCalculator.ParseWorkingDays("[1,2,3,4,5,6,7]");
        Assert.Contains(DayOfWeek.Saturday, days);
        Assert.Contains(DayOfWeek.Sunday, days);
        Assert.Equal(7, days.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("junk")]
    [InlineData("[]")]
    public void ParseWorkingDays_BadOrEmpty_IsMondayToFriday(string? json)
        => Assert.Equal(WorkCalendar.Default.WorkingDays.OrderBy(d => d), WorkCapacityCalculator.ParseWorkingDays(json).OrderBy(d => d));

    [Fact]
    public void FromLegalEntity_UsesItsWindowAndDays()
    {
        var calendar = WorkCapacityCalculator.FromLegalEntity(new LegalEntity
        {
            WorkStartTime = T(8), WorkEndTime = T(14), BreakDurationMinutes = 0, StandardWorkingDays = "[1,2,3,4,5,6]"
        });

        Assert.Equal(6m, calendar.DailyHours);
        Assert.Contains(DayOfWeek.Saturday, calendar.WorkingDays);
    }

    [Fact]
    public void FromLegalEntity_Null_IsDefault()
    {
        var calendar = WorkCapacityCalculator.FromLegalEntity(null);
        Assert.Equal(8m, calendar.DailyHours);
        Assert.Equal(5, calendar.WorkingDays.Count);
    }

    [Fact]
    public void Capacity_IsPeopleTimesWorkingDaysTimesDailyHours()
        // 10 working days x 5 members x 8h = 400h (the module example from the spec).
        => Assert.Equal(400m, WorkCalendar.Default.Capacity(5, new DateOnly(2026, 9, 28), new DateOnly(2026, 10, 9)));

    // An employee on a 09:00-17:00 Mon-Fri legal entity (8h) who moves to 10:00-14:00 Mon-Fri (4h) from Mon 4 Jan 2027,
    // back to the company default from Mon 1 Feb, and to 09:00-13:00 Mon-Wed (4h) from Mon 1 Mar.
    private static readonly Guid Worker = Guid.NewGuid();
    private static readonly DateOnly Start = new(2026, 12, 7);
    private static readonly DateOnly LastChange = new(2027, 3, 1);

    private static readonly LegalEntity Entity = new()
    {
        Id = Guid.NewGuid(), Timezone = "UTC", StandardWorkingDays = "[1,2,3,4,5]",
        WorkStartTime = T(9), WorkEndTime = T(17), BreakDurationMinutes = 0,
    };

    private static EmployeeWorkScheduleLookup Versions() => new(new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>>
    {
        [Worker] =
        [
            new() { EmployeeId = Worker, EffectiveFrom = LastChange, Start = T(9), End = T(13), BreakMinutes = 0, WorkingDays = "[1,2,3]" },
            new() { EmployeeId = Worker, EffectiveFrom = new DateOnly(2027, 1, 4), Start = T(10), End = T(14), BreakMinutes = 0, WorkingDays = "[1,2,3,4,5]" },
            new() { EmployeeId = Worker, EffectiveFrom = new DateOnly(2027, 2, 1), UsesCompanyDefault = true },
        ],
    });

    /// <summary>The obvious per-day answer, for comparison on short ranges.</summary>
    private static decimal DayByDay(EmployeeWorkScheduleLookup lookup, DateOnly from, DateOnly to)
    {
        var total = 0m;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var calendar = WorkCapacityCalculator.FromSchedule(lookup.For(Worker, Entity, day));
            if (calendar.WorkingDays.Contains(day.DayOfWeek))
                total += calendar.DailyHours;
        }
        return total;
    }

    /// <summary>How many of the given weekdays fall in [from, to], counted per weekday (no day walk).</summary>
    private static long WeekdayCount(DateOnly from, DateOnly to, params DayOfWeek[] days) => days.Sum(d =>
    {
        var first = from.DayNumber + ((int)d - (int)from.DayOfWeek + 7) % 7;
        return first > to.DayNumber ? 0L : (to.DayNumber - first) / 7 + 1L;
    });

    [Theory]
    [InlineData("2026-12-07", "2027-06-30")] // every version
    [InlineData("2027-01-06", "2027-02-03")] // starts inside a version, crosses one change
    [InlineData("2027-01-04", "2027-01-04")] // exactly one change date
    [InlineData("2026-12-07", "2027-01-03")] // before any version
    [InlineData("2027-03-02", "2027-02-01")] // end before start
    public void Capacity_across_schedule_versions_matches_the_day_by_day_answer(string from, string to)
    {
        var lookup = Versions();

        Assert.Equal(DayByDay(lookup, DateOnly.Parse(from), DateOnly.Parse(to)),
            WorkCapacityCalculator.Capacity(lookup, Worker, Entity, DateOnly.Parse(from), DateOnly.Parse(to)));
    }

    [Fact]
    public void Capacity_to_a_far_future_date_counts_the_last_version_by_weekday_arithmetic()
    {
        var lookup = Versions();
        var end = new DateOnly(9999, 12, 30);
        var expected = DayByDay(lookup, Start, LastChange.AddDays(-1))
            + 4m * WeekdayCount(LastChange, end, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday);

        Assert.Equal(expected, WorkCapacityCalculator.Capacity(lookup, Worker, Entity, Start, end));
    }

    [Fact]
    public void Capacity_and_working_days_up_to_the_last_representable_date_do_not_overflow()
    {
        var lookup = Versions();
        var expected = DayByDay(lookup, Start, LastChange.AddDays(-1))
            + 4m * WeekdayCount(LastChange, DateOnly.MaxValue, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday);

        Assert.Equal(expected, WorkCapacityCalculator.Capacity(lookup, Worker, Entity, Start, DateOnly.MaxValue));
        // Every tail length up to the last date (the tail loop used to step past it).
        for (var back = 0; back < 7; back++)
        {
            var from = DateOnly.MaxValue.AddDays(-back);
            Assert.Equal(WeekdayCount(from, DateOnly.MaxValue, [.. WorkCalendar.Default.WorkingDays]),
                WorkCalendar.Default.WorkingDaysBetween(from, DateOnly.MaxValue));
        }
        Assert.Equal(WeekdayCount(Start, DateOnly.MaxValue, [.. WorkCalendar.Default.WorkingDays]),
            WorkCalendar.Default.WorkingDaysBetween(Start, DateOnly.MaxValue));
    }

    [Fact]
    public void Capacity_without_versions_is_the_legal_entity_calendar()
        => Assert.Equal(WorkCapacityCalculator.FromLegalEntity(Entity).Capacity(1, Start, new DateOnly(9999, 12, 30)),
            WorkCapacityCalculator.Capacity(EmployeeWorkScheduleLookup.Empty, Worker, Entity, Start, new DateOnly(9999, 12, 30)));

    [Fact]
    public void Change_dates_are_the_versions_starting_after_from_up_to_to_in_order()
        => Assert.Equal([new DateOnly(2027, 2, 1), LastChange],
            Versions().ChangeDates(Worker, new DateOnly(2027, 1, 4), new DateOnly(2027, 3, 1)));
}
