using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public static class EmployeeWorkScheduleSelector
{
    private static readonly IReadOnlyDictionary<Guid, ShiftDefinition> NoShifts = new Dictionary<Guid, ShiftDefinition>();

    /// <summary>
    /// Picks the regular schedule for one employee on <paramref name="date"/>. <paramref name="versions"/> must all
    /// belong to the same employee, in any order. The version with the latest EffectiveFrom on or before the
    /// date wins; no version, or a "use company default" version, falls back to the legal entity. A version that points
    /// to a shift takes the shift's hours on that date.
    /// </summary>
    public static EffectiveWorkSchedule Pick(
        IReadOnlyList<EmployeeWorkSchedule> versions, LegalEntity? legalEntity, DateOnly date,
        IReadOnlyDictionary<Guid, ShiftDefinition>? shifts = null)
    {
        var best = Applying(versions, date);
        if (best is null || best.UsesCompanyDefault)
            return EffectiveWorkSchedule.FromLegalEntity(legalEntity);

        var workingDays = AttendanceScheduleResolver.ParseWorkingDays(best.WorkingDays);
        if (best.ShiftId is Guid shiftId)
            return Find(shifts, shiftId).Schedule(date, workingDays, EffectiveWorkSchedule.KindRegular);

        return new EffectiveWorkSchedule(
            best.Start,
            best.End,
            best.BreakMinutes,
            workingDays,
            EffectiveWorkSchedule.SourceEmployee);
    }

    /// <summary>The full answer for a date: one-day change, then temporary shift, then <see cref="Pick"/>.</summary>
    public static EffectiveWorkSchedule Pick(
        IReadOnlyList<EmployeeWorkSchedule> versions, IReadOnlyList<EmployeeShiftOverride> overrides,
        LegalEntity? legalEntity, DateOnly date, IReadOnlyDictionary<Guid, ShiftDefinition>? shifts)
    {
        EmployeeShiftOverride? day = null, temporary = null;
        foreach (var o in overrides)
        {
            if (!o.Covers(date)) continue;
            if (o.IsDay) day = o;
            else temporary = o;
        }

        if (day?.ShiftId is Guid dayShift)
            return Find(shifts, dayShift).Schedule(
                date, new HashSet<int> { ExpectedWorkdayCalendar.IsoWeekday(date) }, EffectiveWorkSchedule.KindDay);

        var underneath = temporary?.ShiftId is Guid temporaryShift
            ? Find(shifts, temporaryShift).Schedule(
                date, AttendanceScheduleResolver.ParseWorkingDays(temporary.WorkingDays), EffectiveWorkSchedule.KindTemporary)
            : Pick(versions, legalEntity, date, shifts);

        return day is null
            ? underneath
            : new EffectiveWorkSchedule(
                underneath.Start, underneath.End, underneath.BreakMinutes, new HashSet<int>(), EffectiveWorkSchedule.SourceEmployee)
            {
                Kind = EffectiveWorkSchedule.KindDay,
                IsOff = true,
            };
    }

    public static EmployeeWorkSchedule? Applying(IReadOnlyList<EmployeeWorkSchedule> versions, DateOnly date)
    {
        EmployeeWorkSchedule? best = null;
        foreach (var v in versions)
        {
            if (v.EffectiveFrom <= date && (best is null || v.EffectiveFrom > best.EffectiveFrom))
                best = v;
        }
        return best;
    }

    // A foreign key guarantees the shift exists; a missing one means the caller didn't load it. Failing beats silently
    // showing someone company hours.
    private static ShiftDefinition Find(IReadOnlyDictionary<Guid, ShiftDefinition>? shifts, Guid shiftId) =>
        (shifts ?? NoShifts).TryGetValue(shiftId, out var shift)
            ? shift
            : throw new InvalidOperationException($"Shift {shiftId} was not loaded with the schedule.");
}
