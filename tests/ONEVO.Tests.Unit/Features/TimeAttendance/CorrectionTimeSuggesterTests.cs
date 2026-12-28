using FluentAssertions;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class CorrectionTimeSuggesterTests
{
    private static readonly DateOnly Day = new(2026, 12, 7);
    private static readonly TimeZoneInfo Colombo = TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo");
    private static readonly TimeOnly WorkStart = new(9, 30);
    private static readonly TimeOnly WorkEnd = new(18, 0);

    private static SuggestedCorrectionTimes Suggest(params LeaveRequest[] leaves)
        => CorrectionTimeSuggester.Suggest(Day, WorkStart, WorkEnd, Colombo, leaves);

    /// <summary>Leave given in company time (UTC+5:30) and stored in UTC, as the database returns it.</summary>
    private static LeaveRequest Leave(string from, string to, DateOnly? startDay = null, DateOnly? endDay = null, DateOnly? cancelledFrom = null)
        => new()
        {
            StartAt = At(startDay ?? Day, from),
            EndAt = At(endDay ?? Day, to),
            PartialCancelEffectiveDate = cancelledFrom
        };

    private static DateTimeOffset At(DateOnly day, string time)
        => new DateTimeOffset(day.ToDateTime(TimeOnly.Parse(time)), TimeSpan.FromMinutes(330)).ToUniversalTime();

    private static SuggestedCorrectionTimes Times(string? clockIn, string? clockOut)
        => new(clockIn is null ? null : TimeOnly.Parse(clockIn), clockOut is null ? null : TimeOnly.Parse(clockOut));

    [Fact]
    public void NoLeave_UsesTheWorkHours() => Suggest().Should().Be(Times("09:30", "18:00"));

    [Fact]
    public void AfternoonLeave_ClocksOutWhenTheLeaveStarts()
        => Suggest(Leave("14:15", "18:00")).Should().Be(Times("09:30", "14:15"));

    [Fact]
    public void MorningLeave_ClocksInWhenTheLeaveEnds()
        => Suggest(Leave("09:30", "11:00")).Should().Be(Times("11:00", "18:00"));

    [Fact]
    public void LeaveAtBothEnds_MovesBoth()
        => Suggest(Leave("09:00", "11:00"), Leave("16:00", "19:00")).Should().Be(Times("11:00", "16:00"));

    [Fact]
    public void BackToBackLeaves_AreTakenTogether()
        => Suggest(Leave("10:30", "11:15"), Leave("09:30", "10:30")).Should().Be(Times("11:15", "18:00"));

    [Fact]
    public void MiddayLeave_ChangesNothing()
        => Suggest(Leave("12:00", "13:00")).Should().Be(Times("09:30", "18:00"));

    [Fact]
    public void FullDayLeave_SuggestsNothing()
        => Suggest(Leave("00:00", "23:59")).Should().Be(Times(null, null));

    [Fact]
    public void LeaveOnAnotherDay_IsIgnored()
        => Suggest(Leave("14:15", "18:00", Day.AddDays(-1), Day.AddDays(-1)), Leave("09:30", "11:00", Day.AddDays(1), Day.AddDays(1)))
            .Should().Be(Times("09:30", "18:00"));

    [Fact]
    public void MultiDayLeaveStartingInTheAfternoon_ClocksOutWhenItStarts()
        => Suggest(Leave("14:15", "18:00", endDay: Day.AddDays(3))).Should().Be(Times("09:30", "14:15"));

    [Fact]
    public void LeaveCancelledFromThisDay_IsIgnored_ButKeptBeforeThat()
    {
        Suggest(Leave("14:15", "18:00", cancelledFrom: Day)).Should().Be(Times("09:30", "18:00"));
        Suggest(Leave("14:15", "18:00", endDay: Day.AddDays(3), cancelledFrom: Day.AddDays(1))).Should().Be(Times("09:30", "14:15"));
    }

    [Fact]
    public void NoWorkHours_SuggestsNothing()
        => CorrectionTimeSuggester.Suggest(Day, null, null, Colombo, []).Should().Be(Times(null, null));
}
