using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

/// <summary>
/// The work schedule that applies to one employee on one date: either their own effective-dated
/// version or their legal entity's hours.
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
