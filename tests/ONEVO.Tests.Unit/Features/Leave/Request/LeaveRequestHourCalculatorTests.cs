using FluentAssertions;
using ONEVO.Application.Features.Leave.Request.Helpers;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Request;

public class LeaveRequestHourCalculatorTests
{
    private static readonly TimeOnly Start = new(9, 0);
    private static readonly TimeOnly End = new(18, 0);
    private static readonly int[] Weekdays = [1, 2, 3, 4, 5];

    private static LeaveRequestHourCalculationResult Calc(
        DateTimeOffset from, DateTimeOffset to,
        TimeOnly? workStart = null, TimeOnly? workEnd = null, int breakMinutes = 60,
        IReadOnlyCollection<int>? days = null, IReadOnlyCollection<DateOnly>? holidays = null)
    {
        var schedule = new EffectiveWorkSchedule(
            workStart ?? Start, workEnd ?? End, breakMinutes,
            (days ?? Weekdays).ToHashSet(), EffectiveWorkSchedule.SourceLegalEntity);
        return new LeaveRequestHourCalculator().Calculate(new LeaveRequestHourCalculationInput(
            from, to, _ => schedule, holidays ?? []));
    }

    [Fact]
    public void Hours_SpanningChangeDate_UsePerDaySchedule()
    {
        // Mon-Tue: 09-17 with a 60-minute break (7h). From Wed: personal override 10-14, no break (4h).
        var weekdays = new HashSet<int> { 1, 2, 3, 4, 5 };
        var before = new EffectiveWorkSchedule(new TimeOnly(9, 0), new TimeOnly(17, 0), 60, weekdays, EffectiveWorkSchedule.SourceLegalEntity);
        var after = new EffectiveWorkSchedule(new TimeOnly(10, 0), new TimeOnly(14, 0), 0, weekdays, EffectiveWorkSchedule.SourceEmployee);
        var changeDate = new DateOnly(2026, 9, 9); // Wednesday

        var r = new LeaveRequestHourCalculator().Calculate(new LeaveRequestHourCalculationInput(
            new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero),   // Monday
            new DateTimeOffset(2026, 9, 10, 23, 59, 0, TimeSpan.Zero), // Thursday
            date => date < changeDate ? before : after,
            []));

        r.TotalHours.Should().Be(22.00m);
        r.CountedShiftStartDates.Should().Equal(
            new DateOnly(2026, 9, 7), new DateOnly(2026, 9, 8), new DateOnly(2026, 9, 9), new DateOnly(2026, 9, 10));
        r.HoursByShiftStartDate.Should().Equal(7.00m, 7.00m, 4.00m, 4.00m);
    }

    [Fact]
    public void DayWithoutScheduleTimes_CountsAsNotWorking()
    {
        var none = new EffectiveWorkSchedule(null, null, null, new HashSet<int> { 1, 2, 3, 4, 5 }, EffectiveWorkSchedule.SourceLegalEntity);
        var r = new LeaveRequestHourCalculator().Calculate(new LeaveRequestHourCalculationInput(
            new DateTimeOffset(2026, 9, 9, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 9, 23, 0, 0, TimeSpan.Zero),
            _ => none,
            []));
        r.TotalHours.Should().Be(0m);
        r.CountedShiftStartDates.Should().BeEmpty();
    }

    [Fact]
    public void FullDay_ChargesNetWorkDayHours()
    {
        var r = Calc(
            new DateTimeOffset(2026, 9, 9, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 9, 18, 0, 0, TimeSpan.Zero));
        r.TotalHours.Should().Be(8.00m);
        r.CountedShiftStartDates.Should().Equal(new DateOnly(2026, 9, 9));
    }

    [Fact]
    public void AfternoonPartial_DoesNotSubtractBreak()
    {
        var r = Calc(
            new DateTimeOffset(2026, 9, 9, 14, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 9, 18, 0, 0, TimeSpan.Zero));
        r.TotalHours.Should().Be(4.00m);
    }

    [Fact]
    public void OvernightNightShift_FullWindow()
    {
        var r = Calc(
            new DateTimeOffset(2026, 9, 9, 22, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 10, 6, 0, 0, TimeSpan.Zero),
            new TimeOnly(22, 0), new TimeOnly(6, 0), 0);
        r.TotalHours.Should().Be(8.00m);
        r.CountedShiftStartDates.Should().Equal(new DateOnly(2026, 9, 9));
    }

    [Fact]
    public void MultiDay_ThreeFullShifts()
    {
        var r = Calc(
            new DateTimeOffset(2026, 9, 9, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 11, 18, 0, 0, TimeSpan.Zero));
        r.TotalHours.Should().Be(24.00m);
    }

    [Fact]
    public void PartialEdges_FourPlusEightPlusFour()
    {
        var r = Calc(
            new DateTimeOffset(2026, 9, 9, 14, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 11, 13, 0, 0, TimeSpan.Zero));
        r.TotalHours.Should().Be(16.00m);
    }

    [Fact]
    public void WeekendSkip_FriToMon()
    {
        var r = Calc(
            new DateTimeOffset(2026, 9, 11, 9, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 9, 14, 18, 0, 0, TimeSpan.Zero));
        r.TotalHours.Should().Be(16.00m);
    }

    [Fact]
    public void EndAtNotAfterStartAt_Zero()
    {
        var at = new DateTimeOffset(2026, 9, 9, 9, 0, 0, TimeSpan.Zero);
        Calc(at, at).TotalHours.Should().Be(0m);
        Calc(at, at.AddMinutes(-1)).TotalHours.Should().Be(0m);
    }
}
