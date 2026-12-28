using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Common;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>What HR is assigning. No shift means company hours (no end date only). <paramref name="To"/> null means no
/// end date: the shift becomes the regular one. With an end date it is a temporary shift.</summary>
public sealed record ShiftAssignmentTarget(ShiftDefinition? Shift, IReadOnlyList<int> WorkingDays, DateOnly From, DateOnly? To)
{
    public string WorkingDaysJson { get; } = "[" + string.Join(",", WorkingDays.Distinct().Order()) + "]";
    public bool Covers(DateOnly date) => date >= From && (To is not { } end || date <= end);
}

/// <summary>A single day HR adjusted inside the assignment; no shift means Off.</summary>
public sealed record ShiftDayEdit(DateOnly Date, Guid? ShiftId);

/// <summary>All schedule rows of one employee, past and future.</summary>
public sealed record ShiftPersonRows(
    Guid EmployeeId, IReadOnlyList<EmployeeWorkSchedule> Versions, IReadOnlyList<EmployeeShiftOverride> Overrides);

public sealed class RowChanges<T>
{
    public List<T> Added { get; } = [];
    public List<T> Updated { get; } = [];
    public List<T> Removed { get; } = [];
}

/// <summary>The rows to write, the resulting rows, and the earlier plans that disappear or get shorter.</summary>
public sealed record ShiftAssignmentPlan(
    ShiftPersonRows After,
    RowChanges<EmployeeWorkSchedule> Versions,
    RowChanges<EmployeeShiftOverride> Overrides,
    IReadOnlyList<ShiftReplacedPlan> Replaced);

/// <summary>An existing plan the assignment replaces. <paramref name="Kept"/> lists the parts of it that stay.</summary>
public sealed record ShiftReplacedPlan(
    string Kind, Guid? ShiftId, DateOnly From, DateOnly? To, IReadOnlyList<(DateOnly From, DateOnly To)> Kept);

public static class ShiftSuggestedActions
{
    /// <summary>Only company hours are in the way, so nothing HR decided earlier is lost.</summary>
    public const string Change = "change";

    /// <summary>The person already has a shift, personal hours or plans; HR has to decide.</summary>
    public const string Choose = "choose";

    /// <summary>The assignment would change nothing.</summary>
    public const string Already = "already";
}

/// <summary>
/// Works out what assigning a shift does to one employee's rows. Pure, and used by both the preview and the save, so
/// what HR reviewed is what gets saved. It never touches a day before the assignment starts.
/// </summary>
public static class ShiftAssignmentPlanner
{
    public static string Suggest(ShiftPersonRows rows, ShiftAssignmentTarget target)
    {
        var applying = EmployeeWorkScheduleSelector.Applying(rows.Versions, target.From);
        var laterVersion = rows.Versions.Any(v => v.EffectiveFrom > target.From && target.Covers(v.EffectiveFrom));
        var overlapping = rows.Overrides.Where(o => o.Overlaps(target.From, target.To)).ToList();

        if (!laterVersion && overlapping.Count == 0)
        {
            var onCompanyHours = applying is null || applying.UsesCompanyDefault;
            if (target.Shift is null ? onCompanyHours : Matches(applying?.ShiftId, applying?.WorkingDays, target))
                return ShiftSuggestedActions.Already;
            return onCompanyHours ? ShiftSuggestedActions.Change : ShiftSuggestedActions.Choose;
        }

        // One temporary shift that already covers the whole period in the same way.
        if (target is { Shift: not null, To: { } end } && overlapping is [{ IsDay: false } only]
            && only.StartsOn <= target.From && only.EndsOn >= end && Matches(only.ShiftId, only.WorkingDays, target))
            return ShiftSuggestedActions.Already;

        return ShiftSuggestedActions.Choose;
    }

    public static ShiftAssignmentPlan Plan(
        ShiftPersonRows rows, ShiftAssignmentTarget target, IReadOnlyList<ShiftDayEdit> dayEdits,
        Guid tenantId, Guid userId, DateTimeOffset now)
    {
        var versions = rows.Versions.ToList();
        var versionChanges = new RowChanges<EmployeeWorkSchedule>();
        var overrides = rows.Overrides.ToList();
        var overrideChanges = new RowChanges<EmployeeShiftOverride>();
        var replaced = new List<ShiftReplacedPlan>();

        foreach (var existing in rows.Overrides.Where(o => o.Overlaps(target.From, target.To)).OrderBy(o => o.StartsOn))
        {
            overrides.Remove(existing);
            var kept = new List<(DateOnly From, DateOnly To)>();
            if (existing.StartsOn < target.From)
                kept.Add((existing.StartsOn, target.From.AddDays(-1)));
            if (target.To is { } end && existing.EndsOn > end)
                kept.Add((end.AddDays(1), existing.EndsOn));

            if (kept.Count == 0)
                overrideChanges.Removed.Add(existing);
            for (var i = 0; i < kept.Count; i++)
            {
                var part = Copy(existing, kept[i].From, kept[i].To);
                part.UpdatedAt = now;
                if (i == 0)
                    overrideChanges.Updated.Add(part);
                else
                {
                    part.Id = SequentialGuid.NewId();
                    overrideChanges.Added.Add(part);
                }
                overrides.Add(part);
            }
            replaced.Add(new ShiftReplacedPlan(existing.Kind, existing.ShiftId, existing.StartsOn, existing.EndsOn, kept));
        }

        if (target.To is { } endsOn)
        {
            AddOverride(EmployeeShiftOverride.KindTemporary, target.From, endsOn, target.Shift!.Shift.Id, target.WorkingDaysJson);
        }
        else
        {
            var sameDay = versions.Find(v => v.EffectiveFrom == target.From);
            foreach (var later in rows.Versions.Where(v => v.EffectiveFrom > target.From).OrderBy(v => v.EffectiveFrom))
            {
                versions.Remove(later);
                versionChanges.Removed.Add(later);
                replaced.Add(new ShiftReplacedPlan(ShiftAssignmentChange.KindRegular, later.ShiftId, later.EffectiveFrom, null, []));
            }

            // A row on the start date is changed in place: there can only be one per date.
            var row = new EmployeeWorkSchedule
            {
                Id = sameDay?.Id ?? SequentialGuid.NewId(),
                TenantId = tenantId,
                EmployeeId = rows.EmployeeId,
                EffectiveFrom = target.From,
                UsesCompanyDefault = target.Shift is null,
                ShiftId = target.Shift?.Shift.Id,
                WorkingDays = target.Shift is null ? "[]" : target.WorkingDaysJson,
                CreatedByUserId = sameDay?.CreatedByUserId ?? userId,
                CreatedAt = sameDay?.CreatedAt ?? now,
                UpdatedAt = sameDay is null ? null : now,
            };
            if (sameDay is not null)
                versions.Remove(sameDay);
            versions.Add(row);
            (sameDay is null ? versionChanges.Added : versionChanges.Updated).Add(row);
        }

        foreach (var edit in dayEdits)
            AddOverride(EmployeeShiftOverride.KindDay, edit.Date, edit.Date, edit.ShiftId, "[]");

        return new ShiftAssignmentPlan(
            new ShiftPersonRows(rows.EmployeeId, versions, overrides), versionChanges, overrideChanges, replaced);

        void AddOverride(string kind, DateOnly from, DateOnly to, Guid? shiftId, string workingDays)
        {
            var added = new EmployeeShiftOverride
            {
                Id = SequentialGuid.NewId(), TenantId = tenantId, EmployeeId = rows.EmployeeId, Kind = kind, StartsOn = from,
                EndsOn = to, ShiftId = shiftId, WorkingDays = workingDays, CreatedByUserId = userId, CreatedAt = now,
            };
            overrides.Add(added);
            overrideChanges.Added.Add(added);
        }
    }

    private static bool Matches(Guid? shiftId, string? workingDays, ShiftAssignmentTarget target) =>
        shiftId is not null && shiftId == target.Shift?.Shift.Id
        && AttendanceScheduleResolver.ParseWorkingDays(workingDays).SetEquals(target.WorkingDays);

    private static EmployeeShiftOverride Copy(EmployeeShiftOverride o, DateOnly from, DateOnly to) => new()
    {
        Id = o.Id, TenantId = o.TenantId, EmployeeId = o.EmployeeId, Kind = o.Kind, StartsOn = from, EndsOn = to,
        ShiftId = o.ShiftId, WorkingDays = o.WorkingDays, CreatedByUserId = o.CreatedByUserId, CreatedAt = o.CreatedAt,
    };
}
