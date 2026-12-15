using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.WorkManagement.Planner.Contracts;
using ONEVO.Application.Features.WorkManagement.Planner.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement.Planner;

/// <summary>Planner = Calendar (2026-10-27 design, section 4.5, calls C1/C5/C7): a day's work window from the legal entity.</summary>
public class PlannerWorkWindowsTests
{
    private static readonly DateOnly Monday = new(2026, 11, 2);
    private static readonly DateOnly Sunday = new(2026, 11, 8);

    private static LegalEntity Entity(TimeOnly? start = null, TimeOnly? end = null, int? breakMinutes = 60,
        string? timezone = "Asia/Colombo")
        => new()
        {
            Name = "Dapi", Timezone = timezone, StandardWorkingDays = "[1,2,3,4,5]",
            WorkStartTime = start ?? new TimeOnly(9, 0), WorkEndTime = end ?? new TimeOnly(17, 0), BreakDurationMinutes = breakMinutes,
        };

    /// <summary>The legal entity's own hours: the fallback every employee without a schedule of their own gets.</summary>
    private static PlannerWorkWindow? For(LegalEntity? entity, DateOnly day)
        => PlannerWorkWindows.For(entity, EffectiveWorkSchedule.FromLegalEntity(entity), day);

    [Fact]
    public void For_EmployeeOverride_UsesOverrideWindow()
    {
        var own = new EffectiveWorkSchedule(new TimeOnly(10, 0), new TimeOnly(14, 0), 0, new HashSet<int> { 1, 2, 3, 4, 5 },
            EffectiveWorkSchedule.SourceEmployee);

        var window = PlannerWorkWindows.For(Entity(), own, Monday)!;

        Assert.Equal((new TimeOnly(10, 0), new TimeOnly(14, 0), 0, (TimeOnly?)null, true, 240),
            (window.WorkStart, window.WorkEnd, window.BreakMinutes, window.BreakStart, window.IsWorkingDay, window.WorkingMinutes));
    }

    [Fact]
    public void Override_working_days_decide_the_working_day_and_the_zone_still_comes_from_the_legal_entity()
    {
        var mondayOff = new EffectiveWorkSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), 60, new HashSet<int> { 2, 3, 4, 5, 6 },
            EffectiveWorkSchedule.SourceEmployee);

        Assert.Equal((false, 0), (PlannerWorkWindows.For(Entity(), mondayOff, Monday)!.IsWorkingDay,
            PlannerWorkWindows.For(Entity(), mondayOff, Monday)!.WorkingMinutes));
        Assert.Null(PlannerWorkWindows.For(Entity(timezone: null), mondayOff, Monday));
    }

    [Fact]
    public void Configured_weekday_gives_the_window_minus_the_centred_break()
    {
        Assert.Equal(new PlannerWorkWindow(new TimeOnly(9, 0), new TimeOnly(17, 0), 60, new TimeOnly(12, 30), true, 420),
            For(Entity(), Monday));
    }

    [Fact]
    public void Weekend_keeps_the_window_but_has_no_working_minutes()
    {
        var window = For(Entity(), Sunday)!;

        Assert.Equal((false, 0), (window.IsWorkingDay, window.WorkingMinutes));
        Assert.Equal(new TimeOnly(9, 0), window.WorkStart);
    }

    [Fact]
    public void Overnight_or_missing_times_or_missing_zone_is_null()
    {
        Assert.Null(For(Entity(start: new TimeOnly(22, 0), end: new TimeOnly(6, 0)), Monday));
        var noStart = Entity();
        noStart.WorkStartTime = null;
        Assert.Null(For(noStart, Monday));
        Assert.Null(For(Entity(timezone: null), Monday));
    }

    [Fact]
    public void No_break_has_no_break_start()
    {
        var window = For(Entity(breakMinutes: null), Monday)!;

        Assert.Equal((0, (TimeOnly?)null, 480), (window.BreakMinutes, window.BreakStart, window.WorkingMinutes));
    }

    [Fact]
    public void An_odd_break_starts_on_a_quarter_hour()
    {
        // 09:00-17:00 with 45 minutes: (480 - 45) / 2 = 217.5 minutes after 09:00 = 12:37:30, rounded down to 12:30.
        Assert.Equal(new TimeOnly(12, 30), For(Entity(breakMinutes: 45), Monday)!.BreakStart);
    }

    [Fact]
    public void No_legal_entity_is_null()
    {
        Assert.Null(For(null, Monday));
    }
}
