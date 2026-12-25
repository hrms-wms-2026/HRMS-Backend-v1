using System.Globalization;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>The wording used in history, notifications and the assignment review.</summary>
public static class ShiftText
{
    public const string Off = "Off";
    public const string CompanyHours = "Company hours";
    public const string OwnHours = "Own hours";

    /// <summary>"Evening", "Company hours", "Own hours" or "Off".</summary>
    public static string Name(EffectiveWorkSchedule s) =>
        s.IsOff ? Off
        : s.ShiftName ?? (s.Source == EffectiveWorkSchedule.SourceEmployee ? OwnHours : CompanyHours);

    /// <summary>"Evening 14:00–22:00"; just the name when there are no hours.</summary>
    public static string NameWithHours(EffectiveWorkSchedule s) =>
        s.IsOff || s.Start is not { } start || s.End is not { } end ? Name(s) : $"{Name(s)} {Hours(start, end)}";

    public static string Hours(TimeOnly start, TimeOnly end) =>
        $"{start.ToString("HH:mm", CultureInfo.InvariantCulture)}–{end.ToString("HH:mm", CultureInfo.InvariantCulture)}";

    public static string Day(DateOnly date) => date.ToString("d MMM", CultureInfo.InvariantCulture);
    public static string DayWithYear(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>"6 Jan", "18–22 Jan" or "30 Jan – 3 Feb".</summary>
    public static string Range(DateOnly from, DateOnly to) =>
        from == to ? Day(from)
        : from.Year == to.Year && from.Month == to.Month ? $"{from.Day}–{Day(to)}"
        : $"{Day(from)} – {Day(to)}";

    /// <summary>One line per replaced plan: "18–22 Jan · planned temporary Evening shift — Removed".</summary>
    public static string Replaced(ShiftReplacedPlan plan, DateOnly start, IReadOnlyDictionary<Guid, ShiftDefinition> shifts)
    {
        var shift = plan.ShiftId is Guid id ? shifts[id].Shift.Name : null;
        var what = plan.Kind switch
        {
            EmployeeShiftOverride.KindDay =>
                $"{Day(plan.From)} · {shift ?? Off} one-day change",
            EmployeeShiftOverride.KindTemporary =>
                $"{Range(plan.From, plan.To!.Value)} · {(plan.From >= start ? "planned temporary" : "temporary")} {shift} shift",
            _ => $"From {Day(plan.From)} · planned {(shift is null ? "change of hours" : $"{shift} shift")}",
        };
        return plan.Kept.Count == 0
            ? $"{what} — Removed"
            : $"{what} — Kept only {string.Join(" and ", plan.Kept.Select(k => Range(k.From, k.To)))}";
    }
}
