using FluentAssertions;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.TimeAttendance.Alerts;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

/// <summary>Which sessions count as working through approved time off. The shift is 09:00-17:00.</summary>
public sealed class WorkedDuringTimeOffTests
{
    private static readonly DateOnly Day = new(2026, 9, 2), Today = new(2026, 9, 30);

    private static DateTimeOffset At(string time) => new(Day.ToDateTime(TimeOnly.Parse(time)), TimeSpan.Zero);

    private static LeaveRequest Leave(string from, string to) => new() { Id = Guid.NewGuid(), StartAt = At(from), EndAt = At(to) };

    private static AttendancePeriodData Data(string? clockIn, string? clockOut, params LeaveRequest[] leaves) => new(
        [new AttendanceRecord
        {
            Id = Guid.NewGuid(), Date = Day, ExpectedWorkingDay = true, ScheduledStart = new(9, 0), ScheduledEnd = new(17, 0),
            ActualStart = clockIn is null ? null : At(clockIn), ActualEnd = clockOut is null ? null : At(clockOut),
        }],
        TimeZoneInfo.Utc, At("12:00").AddDays(28), Today, 60, new Dictionary<DateOnly, int>(), leaves,
        DateTimeOffset.MinValue, DateTimeOffset.MaxValue,
        ExpectedWorkdayCalendar.Build(new HashSet<int> { 1, 2, 3, 4, 5 }, new HashSet<DateOnly>(), Day, Day, new(2020, 1, 1), null, Today));

    [Theory]
    [InlineData("09:00", "17:00", "09:00", "17:00", 480)] // worked the whole day off
    [InlineData("10:00", "10:10", "09:00", "17:00", 10)] // any work on a full day off is asked about
    [InlineData("13:00", "17:00", "09:00", "13:00", 0)] // morning off, worked the afternoon
    [InlineData("12:50", "17:00", "09:00", "13:00", 0)] // ... and arrived ten minutes early
    [InlineData("09:00", "17:00", "09:00", "13:00", 240)] // morning off, worked it anyway
    [InlineData("18:00", "20:00", "09:00", "17:00", 0)] // after the time off ended
    public void CountsTheTimeWorkedInsideTheTimeOff(string clockIn, string clockOut, string offFrom, string offTo, int minutes)
    {
        var data = Data(clockIn, clockOut, Leave(offFrom, offTo));

        AttendancePeriodCalculator.WorkedDuringTimeOff(data.Records[0], data).Sum(w => w.Minutes).Should().Be(minutes);
        AttendancePeriodCalculator.Classify(data).WorkedDuringTimeOff.Should().Be(minutes > 0 ? 1 : 0);
    }

    [Fact]
    public void WorkingTheOtherHalfOfAHalfDay_RaisesNothing()
    {
        var c = AttendancePeriodCalculator.Classify(Data("13:00", "17:00", Leave("09:00", "13:00")));

        (c.Attended, c.Late, c.EarlyDepartures, c.Absent, c.WorkedDuringTimeOff).Should().Be((1, 0, 0, 0, 0));
        c.Days.Single().Status.Should().Be("present");
    }

    [Fact]
    public void WaitsForTheClockOut() =>
        AttendancePeriodCalculator.Classify(Data("09:00", null, Leave("09:00", "17:00"))).WorkedDuringTimeOff.Should().Be(0);

    [Fact]
    public void TimeOffCancelledFromALaterDay_StillCountsForItsEarlierDays()
    {
        LeaveRequest Cancelled(DateOnly from)
        {
            var leave = Leave("09:00", "17:00");
            leave.PartialCancelEffectiveDate = from;
            return leave;
        }
        AttendancePeriodCalculator.Classify(Data("09:00", "17:00") with { PartlyCancelledLeaves = [Cancelled(Day.AddDays(1))] })
            .WorkedDuringTimeOff.Should().Be(1);
        AttendancePeriodCalculator.Classify(Data("09:00", "17:00") with { PartlyCancelledLeaves = [Cancelled(Day)] })
            .WorkedDuringTimeOff.Should().Be(0);
    }

    [Fact]
    public void ADayGivenBack_IsANormalPresentDay_AndNotLate()
    {
        var data = Data("11:00", "17:00", Leave("09:00", "17:00")) with
        {
            Excused = new Dictionary<string, IReadOnlySet<DateOnly>> { [AttendanceAlertSignals.WorkedDuringTimeOff] = new HashSet<DateOnly> { Day } },
        };

        var c = AttendancePeriodCalculator.Classify(data);

        (c.WorkedDuringTimeOff, c.Attended, c.Late, c.Leave).Should().Be((0, 1, 0, 0));
    }
}
