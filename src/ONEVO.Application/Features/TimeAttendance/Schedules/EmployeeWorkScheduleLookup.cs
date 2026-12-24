using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public sealed class EmployeeWorkScheduleLookup
{
    private static readonly IReadOnlyList<EmployeeWorkSchedule> NoVersions = [];
    private static readonly IReadOnlyList<EmployeeShiftOverride> NoOverrides = [];

    private readonly IReadOnlyDictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> _byEmployee;
    private readonly IReadOnlyDictionary<Guid, IReadOnlyList<EmployeeShiftOverride>> _overrides;
    private readonly IReadOnlyDictionary<Guid, ShiftDefinition> _shifts;

    public EmployeeWorkScheduleLookup(
        IReadOnlyDictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> byEmployee,
        IReadOnlyDictionary<Guid, IReadOnlyList<EmployeeShiftOverride>>? overrides = null,
        IReadOnlyDictionary<Guid, ShiftDefinition>? shifts = null)
    {
        _byEmployee = byEmployee;
        _overrides = overrides ?? new Dictionary<Guid, IReadOnlyList<EmployeeShiftOverride>>();
        _shifts = shifts ?? new Dictionary<Guid, ShiftDefinition>();
    }

    public static EmployeeWorkScheduleLookup Empty { get; } =
        new(new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>>());

    public EffectiveWorkSchedule For(Guid employeeId, LegalEntity? legalEntity, DateOnly date) =>
        EmployeeWorkScheduleSelector.Pick(Versions(employeeId), Overrides(employeeId), legalEntity, date, _shifts);

    /// <summary>The weekdays the employee really works in the week that starts on <paramref name="weekStart"/>, one answer
    /// per date, so an Off day or a one-day shift changes only its own day.</summary>
    public IReadOnlySet<int> WeekDays(Guid employeeId, LegalEntity? legalEntity, DateOnly weekStart) =>
        Enumerable.Range(0, 7).Select(weekStart.AddDays)
            .Where(date => For(employeeId, legalEntity, date).IsWorkingOn(date))
            .Select(ExpectedWorkdayCalendar.IsoWeekday)
            .ToHashSet();

    /// <summary>The dates in (<paramref name="from"/>, <paramref name="to"/>] on which the employee's schedule may change,
    /// in order: a version starts, a temporary shift or one-day change starts or has ended the day before, or one of their
    /// shifts gets new hours. Between two consecutive dates the schedule from <see cref="For"/> is constant, so a range can
    /// be measured piece by piece instead of day by day.</summary>
    public IReadOnlyList<DateOnly> ChangeDates(Guid employeeId, DateOnly from, DateOnly to)
    {
        var versions = Versions(employeeId);
        var overrides = Overrides(employeeId);
        var shiftIds = versions.Select(v => v.ShiftId).Concat(overrides.Select(o => o.ShiftId)).OfType<Guid>().Distinct();

        return versions.Select(v => v.EffectiveFrom)
            .Concat(overrides.Select(o => o.StartsOn))
            .Concat(overrides.Where(o => o.EndsOn < DateOnly.MaxValue).Select(o => o.EndsOn.AddDays(1)))
            .Concat(shiftIds.Where(_shifts.ContainsKey).SelectMany(id => _shifts[id].Times.Select(t => t.EffectiveFrom)))
            .Where(d => d > from && d <= to)
            .Distinct()
            .Order()
            .ToList();
    }

    private IReadOnlyList<EmployeeWorkSchedule> Versions(Guid employeeId) =>
        _byEmployee.TryGetValue(employeeId, out var versions) ? versions : NoVersions;

    private IReadOnlyList<EmployeeShiftOverride> Overrides(Guid employeeId) =>
        _overrides.TryGetValue(employeeId, out var overrides) ? overrides : NoOverrides;
}
