using FluentAssertions;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class AttendanceScheduleResolverTests
{
    private static LegalEntity Entity(string? timezone, TimeOnly? start, TimeOnly? end) =>
        new() { Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), Timezone = timezone, WorkStartTime = start, WorkEndTime = end };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void IsScheduleConfigured_FalseWithoutTimezone(string? timezone) =>
        AttendanceScheduleResolver.IsScheduleConfigured(Entity(timezone, new(9, 0), new(17, 0))).Should().BeFalse();

    [Fact]
    public void IsScheduleConfigured_FalseWithoutStart() =>
        AttendanceScheduleResolver.IsScheduleConfigured(Entity("Asia/Colombo", null, new(17, 0))).Should().BeFalse();

    [Fact]
    public void IsScheduleConfigured_FalseWithoutEnd() =>
        AttendanceScheduleResolver.IsScheduleConfigured(Entity("Asia/Colombo", new(9, 0), null)).Should().BeFalse();

    [Theory]
    [InlineData(17, 9)]
    [InlineData(9, 9)]
    public void IsScheduleConfigured_FalseWhenStartNotBeforeEnd(int startHour, int endHour) =>
        AttendanceScheduleResolver.IsScheduleConfigured(Entity("Asia/Colombo", new(startHour, 0), new(endHour, 0))).Should().BeFalse();

    [Fact]
    public void IsScheduleConfigured_TrueForResolvableTimezoneAndValidHours() =>
        AttendanceScheduleResolver.IsScheduleConfigured(Entity("Asia/Colombo", new(9, 0), new(17, 0))).Should().BeTrue();

    private static EffectiveWorkSchedule Employee(TimeOnly start, TimeOnly end, params int[] days) =>
        new(start, end, null, new HashSet<int>(days), EffectiveWorkSchedule.SourceEmployee);

    [Fact]
    public void Resolve_UsesEmployeeScheduleForLocalDate()
    {
        var le = Entity("Asia/Colombo", new(9, 0), new(17, 0));
        le.StandardWorkingDays = "[1,2,3,4,5]";
        // 2026-12-12 is a Saturday; 05:00 UTC = 10:30 in Colombo.
        var utcNow = new DateTimeOffset(2026, 12, 12, 5, 0, 0, TimeSpan.Zero);
        DateOnly? asked = null;

        var result = AttendanceScheduleResolver.Resolve(
            le, d => { asked = d; return Employee(new(10, 0), new(14, 0), 6); }, utcNow);

        asked.Should().Be(new DateOnly(2026, 12, 12));
        result.Schedule.Start.Should().Be(new TimeOnly(10, 0));
        result.Schedule.End.Should().Be(new TimeOnly(14, 0));
        result.Schedule.RequiredWorkMinutes.Should().Be(240);
        result.Schedule.IsWorkingDay.Should().BeTrue();
    }

    [Fact]
    public void Resolve_EmployeeScheduleWithoutLegalEntityTimezone_IsNotConfigured()
    {
        var le = Entity(null, new(9, 0), new(17, 0));
        var result = AttendanceScheduleResolver.Resolve(
            le, _ => Employee(new(10, 0), new(14, 0), 1, 2, 3, 4, 5, 6, 7), DateTimeOffset.UtcNow);
        result.Schedule.Status.Should().Be("not_configured");
    }

    [Fact]
    public void IsScheduleConfigured_EmployeeOvernight_IsFalse() =>
        AttendanceScheduleResolver.IsScheduleConfigured(
            Entity("Asia/Colombo", new(9, 0), new(17, 0)), Employee(new(22, 0), new(6, 0), 1)).Should().BeFalse();

    [Theory]
    [InlineData(60, 450)]   // 09:30-18:00 with a 60-minute break: 7h30m to work
    [InlineData(null, 510)] // no break configured: the whole shift
    [InlineData(0, 510)]
    [InlineData(-15, 510)]  // a negative break never adds time
    [InlineData(900, 0)]    // a break longer than the shift never goes below zero
    public void RequiredWorkMinutes_IsTheShiftLessTheBreak(int? breakMinutes, int expected) =>
        AttendanceScheduleResolver.RequiredWorkMinutes(new(9, 30), new(18, 0), breakMinutes).Should().Be(expected);

    [Fact]
    public void Resolve_RequiredWorkMinutesExcludesTheBreak()
    {
        var entity = Entity("UTC", new(9, 30), new(18, 0));
        entity.BreakDurationMinutes = 60;

        var schedule = AttendanceScheduleResolver.Resolve(entity, new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)).Schedule;

        schedule.RequiredWorkMinutes.Should().Be(450);
    }

    [Fact]
    public void ResolveForDate_RequiredWorkMinutesExcludesTheBreak()
    {
        var entity = Entity("UTC", new(9, 30), new(18, 0));
        entity.BreakDurationMinutes = 60;

        var schedule = AttendanceScheduleResolver.ResolveForDate(
            entity, new DateOnly(2026, 12, 9), new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)).Schedule;

        schedule.RequiredWorkMinutes.Should().Be(450);
    }

    [Fact]
    public void Resolve_RequiredWorkMinutesExcludesTheEmployeesOwnBreak()
    {
        var le = Entity("UTC", new(9, 0), new(17, 0));
        le.BreakDurationMinutes = 60;
        var own = new EffectiveWorkSchedule(new(10, 0), new(14, 0), 30, new HashSet<int> { 3 }, EffectiveWorkSchedule.SourceEmployee);

        var schedule = AttendanceScheduleResolver.Resolve(le, _ => own, new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)).Schedule;

        schedule.RequiredWorkMinutes.Should().Be(210);
    }
}
