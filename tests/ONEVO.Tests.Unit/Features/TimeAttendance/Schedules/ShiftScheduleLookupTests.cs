using FluentAssertions;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Application.Features.WorkManagement.Leadership.Services;
using ONEVO.Application.Features.WorkManagement.Monitoring.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using static ONEVO.Tests.Unit.Features.TimeAttendance.Schedules.TestShifts;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

/// <summary>Shift design section 2 and 6: which schedule wins on a date, and what every reader makes of a day off, a
/// weekend shift and a holiday shift. The week used is Mon 4 - Sun 10 Jan 2027.</summary>
public sealed class ShiftScheduleLookupTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly DateOnly Mon = new(2027, 1, 4);
    private static readonly DateOnly Wed = Mon.AddDays(2);
    private static readonly DateOnly Sat = Mon.AddDays(5);
    private static readonly DateOnly Sun = Mon.AddDays(6);

    private static readonly LegalEntity Company = new()
    {
        Id = Guid.NewGuid(), Timezone = "UTC", WorkStartTime = new(9, 0), WorkEndTime = new(18, 0),
        BreakDurationMinutes = 60, StandardWorkingDays = "[1,2,3,4,5]",
    };

    private static readonly ShiftDefinition Morning = Create("Morning", new(6, 0), new(14, 0));
    private static readonly ShiftDefinition Evening = Create("Evening", new(14, 0), new(22, 0));

    private static EmployeeWorkScheduleLookup Lookup(
        IEnumerable<EmployeeWorkSchedule>? versions = null, IEnumerable<EmployeeShiftOverride>? overrides = null, params ShiftDefinition[] shifts) =>
        new(new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> { [Id] = (versions ?? []).ToList() },
            new Dictionary<Guid, IReadOnlyList<EmployeeShiftOverride>> { [Id] = (overrides ?? []).ToList() },
            (shifts.Length == 0 ? [Morning, Evening] : shifts).ToDictionary(s => s.Shift.Id));

    private static string? Name(EmployeeWorkScheduleLookup lookup, DateOnly date) => lookup.For(Id, Company, date).ShiftName;

    [Fact]
    public void OneDayChange_BeatsTemporary_WhichBeatsRegular_WhichBeatsCompanyHours()
    {
        var lookup = Lookup(
            [Regular(Id, Mon, Morning)],
            [Temporary(Id, Mon.AddDays(1), Mon.AddDays(3), Evening), Day(Id, Wed, Morning)]);

        lookup.For(Id, Company, Mon.AddDays(-1)).Kind.Should().Be(EffectiveWorkSchedule.KindCompany);
        lookup.For(Id, Company, Mon).Kind.Should().Be(EffectiveWorkSchedule.KindRegular);
        lookup.For(Id, Company, Mon.AddDays(1)).Kind.Should().Be(EffectiveWorkSchedule.KindTemporary);
        Name(lookup, Mon.AddDays(1)).Should().Be("Evening");
        lookup.For(Id, Company, Wed).Kind.Should().Be(EffectiveWorkSchedule.KindDay);
        Name(lookup, Wed).Should().Be("Morning");
    }

    [Fact]
    public void TemporaryShift_EndsAndReturnsToRegular_OrToCompanyHours()
    {
        var temporary = Temporary(Id, Mon, Wed, Evening);

        Name(Lookup([Regular(Id, Mon.AddDays(-30), Morning)], [temporary]), Wed.AddDays(1)).Should().Be("Morning");
        Lookup(overrides: [temporary]).For(Id, Company, Wed.AddDays(1)).Should().BeEquivalentTo(EffectiveWorkSchedule.FromLegalEntity(Company));
    }

    [Fact]
    public void Off_IsNotAWorkingDay_ButStillAConfiguredSchedule()
    {
        var off = Lookup([Regular(Id, Mon, Morning)], [Day(Id, Wed, null)]).For(Id, Company, Wed);

        off.IsOff.Should().BeTrue();
        off.IsWorkingOn(Wed).Should().BeFalse();
        off.WorkingDays.Should().BeEmpty();
        var day = AttendanceScheduleResolver.ResolveForDate(Company, _ => off, Wed, DateTimeOffset.UnixEpoch).Schedule;
        day.Status.Should().Be("configured", "clock-in must treat it like a weekend");
        day.IsWorkingDay.Should().BeFalse();
    }

    [Fact]
    public void WeekendOneDayShift_IsWorked_OnThatDateOnly()
    {
        var lookup = Lookup([Regular(Id, Mon, Morning)], [Day(Id, Sat, Evening)]);

        lookup.For(Id, Company, Sat).IsWorkingOn(Sat).Should().BeTrue();
        lookup.For(Id, Company, Sun).IsWorkingOn(Sun).Should().BeFalse();
        lookup.WeekDays(Id, Company, Mon).Should().BeEquivalentTo([1, 2, 3, 4, 5, 6]);
    }

    [Fact]
    public void NewShiftTimes_ApplyFromTheirDate_AndLeaveEarlierDaysAlone()
    {
        var changed = Morning.WithTimesFrom(Wed, new(7, 0), new(15, 0));
        var lookup = Lookup([Regular(Id, Mon, Morning)], [], changed);

        lookup.For(Id, Company, Wed.AddDays(-1)).Start.Should().Be(new TimeOnly(6, 0));
        lookup.For(Id, Company, Wed).Start.Should().Be(new TimeOnly(7, 0));
        lookup.ChangeDates(Id, Mon, Sun).Should().Equal(Wed);
    }

    [Fact]
    public void ChangeDates_IncludeTheStartAndTheDayAfterTheEnd()
    {
        var lookup = Lookup(overrides: [Temporary(Id, Mon.AddDays(1), Mon.AddDays(2), Evening), Day(Id, Sat, Evening)]);

        lookup.ChangeDates(Id, Mon, Sun).Should().Equal(Mon.AddDays(1), Mon.AddDays(3), Sat, Sun);
    }

    [Fact]
    public void Capacity_SkipsADayOff_AndCountsAWeekendShift()
    {
        WorkCapacityCalculator.Capacity(Lookup([Regular(Id, Mon, Morning)]), Id, Company, Mon, Sun).Should().Be(40m);
        WorkCapacityCalculator.Capacity(Lookup([Regular(Id, Mon, Morning)], [Day(Id, Wed, null)]), Id, Company, Mon, Sun).Should().Be(32m);
        WorkCapacityCalculator.Capacity(Lookup([Regular(Id, Mon, Morning)], [Day(Id, Sat, Evening)]), Id, Company, Mon, Sun).Should().Be(48m);
        WorkCapacityCalculator.Capacity(Lookup(overrides: [Day(Id, Wed, null)]), Id, Company, Wed, Wed).Should().Be(0m);
    }

    [Fact]
    public void LeaveHours_UseThatDatesShift_AndSkipADayOff()
    {
        var lookup = Lookup([Regular(Id, Mon, Morning)], [Day(Id, Wed, null), Day(Id, Sat, Evening)]);
        var start = new DateTimeOffset(Mon.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        var result = new LeaveRequestHourCalculator().Calculate(new LeaveRequestHourCalculationInput(
            start, start.AddDays(7), d => lookup.For(Id, Company, d), []));

        result.CountedShiftStartDates.Should().Equal(Mon, Mon.AddDays(1), Mon.AddDays(3), Mon.AddDays(4), Sat);
        result.TotalHours.Should().Be(40m);
    }

    [Fact]
    public void Holiday_IsOffForRegularAndTemporaryShifts_ButWorkedWithAOneDayShift()
    {
        var holidays = new HashSet<DateOnly> { Wed };
        HashSet<DateOnly> OffFor(EmployeeWorkScheduleLookup lookup) =>
            EffectiveWorkSchedule.HolidaysOff(holidays, d => lookup.For(Id, Company, d));

        OffFor(Lookup([Regular(Id, Mon, Morning)])).Should().Contain(Wed);
        OffFor(Lookup(overrides: [Temporary(Id, Mon, Sun, Evening)])).Should().Contain(Wed);
        OffFor(Lookup(overrides: [Day(Id, Wed, null)])).Should().Contain(Wed);
        OffFor(Lookup(overrides: [Day(Id, Wed, Evening)])).Should().BeEmpty();
        holidays.Should().Contain(Wed, "the shared set is never changed");
    }

    [Fact]
    public void LedTime_ADayOffExpectsNothing_InsteadOfNoSchedule()
    {
        var off = Lookup(overrides: [Day(Id, Wed, null)]).For(Id, Company, Wed);

        LedTimeProgressCalculator.ExpectedMinutes(
                _ => (off.WorkingDays, off.Start!.Value, off.End!.Value), new HashSet<DateOnly>(), Wed, Wed,
                new DateOnly(2020, 1, 1), null, new Dictionary<DateOnly, decimal?>())
            .Should().Be(0);
    }

    [Fact]
    public void AShiftThatWasNotLoaded_FailsInsteadOfShowingCompanyHours()
    {
        var lookup = new EmployeeWorkScheduleLookup(
            new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> { [Id] = [Regular(Id, Mon, Morning)] });

        lookup.Invoking(l => l.For(Id, Company, Mon)).Should().Throw<InvalidOperationException>();
    }
}
