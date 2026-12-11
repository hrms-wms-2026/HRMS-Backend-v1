using ONEVO.Application.Common.Helpers;
using ONEVO.Application.Features.TimeAttendance.Schedules;

namespace ONEVO.Application.Features.Leave.Request.Helpers;

public sealed record LeaveRequestHourCalculationInput(
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    // The employee's schedule effective on a shift's start date (their own version or the legal entity's hours).
    Func<DateOnly, EffectiveWorkSchedule> ScheduleFor,
    IReadOnlyCollection<DateOnly> HolidayDates);

public sealed record LeaveRequestHourCalculationResult(
    decimal TotalHours,
    IReadOnlyList<DateOnly> CountedShiftStartDates,
    IReadOnlyList<decimal> HoursByShiftStartDate);

public sealed class LeaveRequestHourCalculator
{
    public static DateTimeOffset ToNaiveLocalClock(DateTimeOffset value, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(value, zone);
        return new DateTimeOffset(
            local.Year, local.Month, local.Day, local.Hour, local.Minute, local.Second, local.Millisecond, TimeSpan.Zero);
    }

    public LeaveRequestHourCalculationResult Calculate(LeaveRequestHourCalculationInput input)
    {
        if (input.EndAt <= input.StartAt)
            return new(0m, [], []);

        var holidays = input.HolidayDates.ToHashSet();
        var counted = new List<DateOnly>();
        var hoursByDate = new List<decimal>();
        decimal total = 0m;

        // Start a day early: an overnight shift that began the day before can reach into the request.
        // Days whose shift does not overlap the request are dropped by the overlap check below.
        var fromDate = DateOnly.FromDateTime(input.StartAt.UtcDateTime).AddDays(-1);
        var toDate = DateOnly.FromDateTime(input.EndAt.UtcDateTime);

        for (var date = fromDate; date <= toDate; date = date.AddDays(1))
        {
            // Each day follows the schedule in force on that day; a day without times is not a working day.
            var schedule = input.ScheduleFor(date);
            if (schedule.Start is not TimeOnly workStart || schedule.End is not TimeOnly workEnd)
                continue;

            var iso = date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;
            if (!schedule.WorkingDays.Contains(iso) || holidays.Contains(date))
                continue;

            var workDayHours = WorkDayHoursCalculator.Compute(workStart, workEnd, schedule.BreakMinutes ?? 0);
            if (workDayHours <= 0m)
                continue;

            var (shiftStart, shiftEnd) = WorkDayHoursCalculator.ShiftInterval(date, workStart, workEnd);
            var shiftStartDto = new DateTimeOffset(DateTime.SpecifyKind(shiftStart, DateTimeKind.Utc));
            var shiftEndDto = new DateTimeOffset(DateTime.SpecifyKind(shiftEnd, DateTimeKind.Utc));

            var overlapStart = input.StartAt > shiftStartDto ? input.StartAt : shiftStartDto;
            var overlapEnd = input.EndAt < shiftEndDto ? input.EndAt : shiftEndDto;
            if (overlapEnd <= overlapStart)
                continue;

            var overlapHours = (decimal)(overlapEnd - overlapStart).TotalHours;
            var fullHours = (decimal)(shiftEndDto - shiftStartDto).TotalHours;
            var charged = overlapHours >= fullHours - 0.01m
                ? workDayHours
                : decimal.Round(overlapHours, 2, MidpointRounding.AwayFromZero);
            total += charged;
            counted.Add(date);
            hoursByDate.Add(charged);
        }

        return new(decimal.Round(total, 2, MidpointRounding.AwayFromZero), counted, hoursByDate);
    }
}
