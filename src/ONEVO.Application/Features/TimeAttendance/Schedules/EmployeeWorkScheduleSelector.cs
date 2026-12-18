using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public static class EmployeeWorkScheduleSelector
{
    /// <summary>
    /// Picks the schedule for one employee on <paramref name="date"/>. <paramref name="versions"/> must all
    /// belong to the same employee, in any order. The version with the latest EffectiveFrom on or before the
    /// date wins; no version, or a "use company default" version, falls back to the legal entity.
    /// </summary>
    public static EffectiveWorkSchedule Pick(
        IReadOnlyList<EmployeeWorkSchedule> versions, LegalEntity? legalEntity, DateOnly date)
    {
        EmployeeWorkSchedule? best = null;
        foreach (var v in versions)
        {
            if (v.EffectiveFrom <= date && (best is null || v.EffectiveFrom > best.EffectiveFrom))
                best = v;
        }

        if (best is null || best.UsesCompanyDefault)
            return EffectiveWorkSchedule.FromLegalEntity(legalEntity);

        return new EffectiveWorkSchedule(
            best.Start,
            best.End,
            best.BreakMinutes,
            AttendanceScheduleResolver.ParseWorkingDays(best.WorkingDays),
            EffectiveWorkSchedule.SourceEmployee);
    }
}
