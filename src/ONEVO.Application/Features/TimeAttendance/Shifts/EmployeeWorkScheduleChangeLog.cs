using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>Makes a change on the employee's profile card behave like one on the Shifts screen: it waits for other schedule
/// changes of the company and leaves a line in the same history.</summary>
public sealed class EmployeeWorkScheduleChangeLog(ShiftChangeWriter writer, ShiftScheduleReader reader)
{
    public Task<T> RunAsync<T>(Guid legalEntityId, Func<CancellationToken, Task<T>> change, CancellationToken ct) =>
        writer.RunAsync(legalEntityId, change, ct);

    /// <summary>Stages the history line; call before saving. <paramref name="added"/> is the new or edited version, null for
    /// a removed one.</summary>
    public async Task RecordAsync(
        Guid employeeId, LegalEntity legalEntity, DateOnly from, Guid versionId, EmployeeWorkSchedule? added, CancellationToken ct)
    {
        var set = await reader.LoadAsync(legalEntity.Id, [employeeId], ct);
        var before = set.Of(employeeId);
        var after = before with { Versions = [.. before.Versions.Where(v => v.Id != versionId), .. added is null ? [] : new[] { added }] };
        writer.AddHistory(
            employeeId, ShiftAssignmentChange.KindRegular, Label(before), Label(after), from, null,
            EmployeeWorkScheduleText.Days(Pick(after).WorkingDays));

        EffectiveWorkSchedule Pick(ShiftPersonRows rows) => EmployeeWorkScheduleSelector.Pick(rows.Versions, legalEntity, from, set.Shifts);
        string Label(ShiftPersonRows rows) => ShiftText.NameWithHours(Pick(rows));
    }
}
