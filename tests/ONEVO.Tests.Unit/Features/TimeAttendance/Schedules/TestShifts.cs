using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

/// <summary>Builders for shift test data.</summary>
internal static class TestShifts
{
    public static ShiftDefinition Create(string name, TimeOnly start, TimeOnly end, int breakMinutes = 0, Guid? legalEntityId = null)
    {
        var shift = new Shift { Id = Guid.NewGuid(), Name = name, Colour = "blue", LegalEntityId = legalEntityId ?? Guid.Empty };
        return new ShiftDefinition(shift, [Time(shift.Id, new DateOnly(2020, 1, 1), start, end, breakMinutes)]);
    }

    public static ShiftDefinition WithTimesFrom(this ShiftDefinition shift, DateOnly from, TimeOnly start, TimeOnly end) =>
        new(shift.Shift, shift.Times.Append(Time(shift.Shift.Id, from, start, end, 0)));

    private static ShiftTime Time(Guid shiftId, DateOnly from, TimeOnly start, TimeOnly end, int breakMinutes) =>
        new() { Id = Guid.NewGuid(), ShiftId = shiftId, EffectiveFrom = from, Start = start, End = end, BreakMinutes = breakMinutes };

    public static EmployeeWorkSchedule Regular(Guid employeeId, DateOnly from, ShiftDefinition shift, params int[] days) => new()
    {
        Id = Guid.NewGuid(), EmployeeId = employeeId, EffectiveFrom = from, ShiftId = shift.Shift.Id, WorkingDays = Json(days),
    };

    public static EmployeeShiftOverride Temporary(Guid employeeId, DateOnly from, DateOnly to, ShiftDefinition shift, params int[] days) => new()
    {
        Id = Guid.NewGuid(), EmployeeId = employeeId, Kind = EmployeeShiftOverride.KindTemporary, StartsOn = from, EndsOn = to,
        ShiftId = shift.Shift.Id, WorkingDays = Json(days),
    };

    public static EmployeeShiftOverride Day(Guid employeeId, DateOnly date, ShiftDefinition? shift) => new()
    {
        Id = Guid.NewGuid(), EmployeeId = employeeId, Kind = EmployeeShiftOverride.KindDay, StartsOn = date, EndsOn = date,
        ShiftId = shift?.Shift.Id,
    };

    private static string Json(int[] days) => "[" + string.Join(",", days.Length == 0 ? [1, 2, 3, 4, 5] : days) + "]";
}
