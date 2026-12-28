using ONEVO.Domain.Features.Leave.Request.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Services;

/// <summary>The clock-in and clock-out times a correction form starts with: the day's work hours, moved past approved
/// leave at either end of the day.</summary>
public static class CorrectionTimeSuggester
{
    /// <summary>
    /// Leave at the start of the day moves the clock-in to when that leave ends (leave 9:30-11:00 gives 11:00); leave at
    /// the end of the day moves the clock-out to when that leave starts (leave 14:15-18:00 gives 14:15). Leave in the
    /// middle of the day changes neither. Both are null when the day has no work hours or is fully on leave.
    /// </summary>
    /// <param name="leaves">Approved and partially cancelled leave of the employee; other days are ignored.</param>
    public static SuggestedCorrectionTimes Suggest(
        DateOnly workDate, TimeOnly? workStart, TimeOnly? workEnd, TimeZoneInfo zone, IEnumerable<LeaveRequest> leaves)
    {
        if (workStart is not TimeOnly start || workEnd is not TimeOnly end || start >= end)
            return new(null, null);

        var dayStart = workDate.ToDateTime(start);
        var dayEnd = workDate.ToDateTime(end);
        var intervals = leaves
            // A partial cancellation keeps only the days before its effective date as leave.
            .Where(leave => leave.PartialCancelEffectiveDate is not DateOnly cancelledFrom || workDate < cancelledFrom)
            .Select(leave => (
                Start: TimeZoneInfo.ConvertTime(leave.StartAt, zone).DateTime,
                End: TimeZoneInfo.ConvertTime(leave.EndAt, zone).DateTime))
            .Where(leave => leave.End > leave.Start)
            .ToList();

        var clockIn = dayStart;
        foreach (var leave in intervals.OrderBy(leave => leave.Start))
            if (leave.Start <= clockIn && leave.End > clockIn)
                clockIn = leave.End;

        var clockOut = dayEnd;
        foreach (var leave in intervals.OrderByDescending(leave => leave.End))
            if (leave.End >= clockOut && leave.Start < clockOut)
                clockOut = leave.Start;

        return clockIn >= clockOut
            ? new(null, null)
            : new(TimeOnly.FromDateTime(clockIn), TimeOnly.FromDateTime(clockOut));
    }
}

public sealed record SuggestedCorrectionTimes(TimeOnly? ClockIn, TimeOnly? ClockOut);
