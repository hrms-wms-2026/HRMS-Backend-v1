using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

/// <summary>
/// The work schedule that applies to one employee on one date: a one-day change, a temporary shift, their own
/// effective-dated version (a regular shift or personal hours), or their legal entity's hours.
/// <para><see cref="WorkingDays"/> answers for that date: a one-day shift lists only that date's weekday and Off lists
/// none. An empty set therefore means "not working", never Monday to Friday.</para>
/// </summary>
public sealed record EffectiveWorkSchedule(
    TimeOnly? Start,
    TimeOnly? End,
    int? BreakMinutes,
    IReadOnlySet<int> WorkingDays,
    string Source)
{
    public const string SourceEmployee = "employee";
    public const string SourceLegalEntity = "legal_entity";

    public const string KindCompany = "company";
    public const string KindRegular = "regular";
    public const string KindTemporary = "temporary";
    public const string KindDay = "day";

    /// <summary>Which rule gave this schedule.</summary>
    public string Kind { get; init; } = Source == SourceEmployee ? KindRegular : KindCompany;

    /// <summary>The shift, when the schedule comes from one.</summary>
    public Guid? ShiftId { get; init; }
    public string? ShiftName { get; init; }
    public string? ShiftColour { get; init; }

    /// <summary>A one-day change to Off. The times stay those of the schedule underneath, so attendance treats the day
    /// like a weekend and not like a missing schedule.</summary>
    public bool IsOff { get; init; }

    /// <summary>Only an explicit one-day shift makes someone work on a public holiday.</summary>
    public bool WorksOnHoliday => Kind == KindDay && !IsOff;

    public bool IsWorkingOn(DateOnly date) => WorkingDays.Contains(ExpectedWorkdayCalendar.IsoWeekday(date));

    /// <summary>The holidays this person is really off on: every holiday except those they were given a one-day shift for.
    /// Returns a new set; <paramref name="holidays"/> may be shared between employees.</summary>
    public static HashSet<DateOnly> HolidaysOff(
        IEnumerable<DateOnly> holidays, Func<DateOnly, EffectiveWorkSchedule> scheduleOn) =>
        holidays.Where(date => !scheduleOn(date).WorksOnHoliday).ToHashSet();

    public static EffectiveWorkSchedule FromLegalEntity(LegalEntity? le) =>
        le is null
            ? new EffectiveWorkSchedule(null, null, null, AttendanceScheduleResolver.ParseWorkingDays(null), SourceLegalEntity)
            : new EffectiveWorkSchedule(
                le.WorkStartTime,
                le.WorkEndTime,
                le.BreakDurationMinutes,
                AttendanceScheduleResolver.ParseWorkingDays(le.StandardWorkingDays),
                SourceLegalEntity);
}
