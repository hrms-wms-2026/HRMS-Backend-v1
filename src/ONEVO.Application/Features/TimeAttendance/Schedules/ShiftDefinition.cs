using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

/// <summary>A shift with its dated hours.</summary>
public sealed class ShiftDefinition(Shift shift, IEnumerable<ShiftTime> times)
{
    public Shift Shift { get; } = shift;

    /// <summary>Oldest first. A shift is always created with one row.</summary>
    public IReadOnlyList<ShiftTime> Times { get; } = times.OrderBy(t => t.EffectiveFrom).ToList();

    /// <summary>The hours on a date. A date before the first row uses that first row, so an assignment is never left
    /// without hours.</summary>
    public ShiftTime On(DateOnly date) => Times.LastOrDefault(t => t.EffectiveFrom <= date) ?? Times[0];

    public EffectiveWorkSchedule Schedule(DateOnly date, IReadOnlySet<int> workingDays, string kind)
    {
        var time = On(date);
        return new EffectiveWorkSchedule(time.Start, time.End, time.BreakMinutes, workingDays, EffectiveWorkSchedule.SourceEmployee)
        {
            Kind = kind,
            ShiftId = Shift.Id,
            ShiftName = Shift.Name,
            ShiftColour = Shift.Colour,
        };
    }
}
