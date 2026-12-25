using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>Every schedule row (past and future) of a group of employees, with the shifts they point to.</summary>
public sealed class ShiftScheduleSet(
    IReadOnlyDictionary<Guid, ShiftPersonRows> rows, IReadOnlyDictionary<Guid, ShiftDefinition> shifts)
{
    public IReadOnlyDictionary<Guid, ShiftDefinition> Shifts { get; } = shifts;
    public ShiftPersonRows Of(Guid employeeId) => rows.GetValueOrDefault(employeeId) ?? new ShiftPersonRows(employeeId, [], []);
    public EmployeeWorkScheduleLookup Lookup(Guid employeeId) => Lookup(Of(employeeId));
    public EmployeeWorkScheduleLookup Lookup(ShiftPersonRows person) => new(
        new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> { [person.EmployeeId] = person.Versions },
        new Dictionary<Guid, IReadOnlyList<EmployeeShiftOverride>> { [person.EmployeeId] = person.Overrides },
        Shifts);
}

public sealed class ShiftScheduleReader(
    ICurrentUser currentUser, IEmployeeWorkScheduleRepository versions, IShiftRepository shifts)
{
    public async Task<ShiftScheduleSet> LoadAsync(Guid legalEntityId, IReadOnlyCollection<Guid> employeeIds, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var definitions = (await shifts.ListAsync(tenantId, legalEntityId, ct)).ToDictionary(d => d.Shift.Id);
        if (employeeIds.Count == 0)
            return new ShiftScheduleSet(new Dictionary<Guid, ShiftPersonRows>(), definitions);

        var versionRows = await versions.ListForEmployeesAsync(tenantId, employeeIds, DateOnly.MaxValue, ct);
        var overrideRows = await shifts.ListOverridesAsync(tenantId, employeeIds, DateOnly.MaxValue, ct);

        // Someone who moved here from another company still has that company's shifts in their past.
        var missing = versionRows.Select(v => v.ShiftId).Concat(overrideRows.Select(o => o.ShiftId)).OfType<Guid>()
            .Where(id => !definitions.ContainsKey(id)).Distinct().ToList();
        if (missing.Count > 0)
            foreach (var (id, definition) in await shifts.ListDefinitionsAsync(tenantId, missing, ct))
                definitions[id] = definition;

        var byVersion = versionRows.ToLookup(v => v.EmployeeId);
        var byOverride = overrideRows.ToLookup(o => o.EmployeeId);
        return new ShiftScheduleSet(
            employeeIds.Distinct().ToDictionary(id => id, id => new ShiftPersonRows(id, byVersion[id].ToList(), byOverride[id].ToList())),
            definitions);
    }

    /// <summary>Changes whenever something the review of this person was based on changes: their rows, or the hours and
    /// active state of the shift being assigned.</summary>
    public static string Version(ShiftPersonRows rows, ShiftDefinition? target)
    {
        var text = new StringBuilder();
        foreach (var v in rows.Versions.OrderBy(v => v.EffectiveFrom))
            text.Append(CultureInfo.InvariantCulture,
                $"v|{v.Id:N}|{v.EffectiveFrom:O}|{v.UsesCompanyDefault}|{v.ShiftId:N}|{v.Start:O}|{v.End:O}|{v.BreakMinutes}|{v.WorkingDays};");
        foreach (var o in rows.Overrides.OrderBy(o => o.StartsOn).ThenBy(o => o.Id))
            text.Append(CultureInfo.InvariantCulture, $"o|{o.Id:N}|{o.Kind}|{o.StartsOn:O}|{o.EndsOn:O}|{o.ShiftId:N}|{o.WorkingDays};");
        if (target is not null)
        {
            text.Append(CultureInfo.InvariantCulture, $"s|{target.Shift.Id:N}|{target.Shift.IsActive};");
            foreach (var t in target.Times)
                text.Append(CultureInfo.InvariantCulture, $"t|{t.EffectiveFrom:O}|{t.Start:O}|{t.End:O}|{t.BreakMinutes};");
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..32];
    }

    /// <summary>The regular schedule (shift, own hours or company hours) on a date, without dated exceptions.</summary>
    public static ShiftScheduleSummary Regular(ShiftPersonRows rows, ShiftScheduleSet set, LegalEntity legalEntity, DateOnly date)
    {
        var schedule = EmployeeWorkScheduleSelector.Pick(rows.Versions, legalEntity, date, set.Shifts);
        var applying = EmployeeWorkScheduleSelector.Applying(rows.Versions, date);
        return Summary(schedule, applying is { UsesCompanyDefault: false } ? applying.EffectiveFrom : null, null);
    }

    /// <summary>The temporary shift on a date, else the regular schedule. One-day changes are left out.</summary>
    public static ShiftScheduleSummary Current(ShiftPersonRows rows, ShiftScheduleSet set, LegalEntity legalEntity, DateOnly date) =>
        rows.Overrides.FirstOrDefault(o => !o.IsDay && o.Covers(date)) is { } temporary
            ? Temporary(temporary, set, date)
            : Regular(rows, set, legalEntity, date);

    public static ShiftScheduleSummary Temporary(
        EmployeeShiftOverride temporary, ShiftScheduleSet set, DateOnly date) =>
        Summary(
            set.Shifts[temporary.ShiftId!.Value].Schedule(
                date, AttendanceScheduleResolver.ParseWorkingDays(temporary.WorkingDays), EffectiveWorkSchedule.KindTemporary),
            temporary.StartsOn, temporary.EndsOn);

    private static ShiftScheduleSummary Summary(EffectiveWorkSchedule s, DateOnly? from, DateOnly? to) =>
        new(s.Kind, ShiftText.Name(s), s.ShiftColour, s.ShiftId, s.Start, s.End, s.WorkingDays.Order().ToList(), from, to);
}
