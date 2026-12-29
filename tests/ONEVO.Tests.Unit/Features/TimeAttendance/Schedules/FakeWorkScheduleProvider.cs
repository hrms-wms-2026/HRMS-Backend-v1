using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

/// <summary>In-memory IEmployeeWorkScheduleProvider for reader tests. With no versions added every
/// employee falls back to their legal entity, exactly as before employee schedules existed.</summary>
internal sealed class FakeWorkScheduleProvider : IEmployeeWorkScheduleProvider
{
    private readonly List<EmployeeWorkSchedule> _versions = [];
    private readonly List<EmployeeShiftOverride> _overrides = [];
    private readonly Dictionary<Guid, ShiftDefinition> _shifts = [];

    public int LoadCalls { get; private set; }
    public IReadOnlyCollection<Guid>? LastEmployeeIds { get; private set; }
    public DateOnly? LastUpTo { get; private set; }

    public static FakeWorkScheduleProvider None() => new();

    public FakeWorkScheduleProvider Add(
        Guid employeeId, DateOnly effectiveFrom, TimeOnly start, TimeOnly end, int? breakMinutes, params int[] workingDays)
    {
        _versions.Add(new EmployeeWorkSchedule
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            EffectiveFrom = effectiveFrom,
            Start = start,
            End = end,
            BreakMinutes = breakMinutes,
            WorkingDays = "[" + string.Join(",", workingDays) + "]",
        });
        return this;
    }

    public ShiftDefinition AddShift(string name, TimeOnly start, TimeOnly end, int breakMinutes = 0)
    {
        var shift = TestShifts.Create(name, start, end, breakMinutes);
        _shifts[shift.Shift.Id] = shift;
        return shift;
    }

    /// <summary>A one-day change; no shift means Off.</summary>
    public FakeWorkScheduleProvider AddDay(Guid employeeId, DateOnly date, ShiftDefinition? shift)
    {
        _overrides.Add(TestShifts.Day(employeeId, date, shift));
        return this;
    }

    public FakeWorkScheduleProvider AddTemporary(
        Guid employeeId, DateOnly from, DateOnly to, ShiftDefinition shift, params int[] workingDays)
    {
        _overrides.Add(TestShifts.Temporary(employeeId, from, to, shift, workingDays));
        return this;
    }

    public Task<EmployeeWorkScheduleLookup> LoadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)
    {
        LoadCalls++;
        LastEmployeeIds = employeeIds;
        LastUpTo = upTo;
        var grouped = _versions
            .Where(v => employeeIds.Contains(v.EmployeeId) && v.EffectiveFrom <= upTo)
            .GroupBy(v => v.EmployeeId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EmployeeWorkSchedule>)g.ToList());
        var overrides = _overrides
            .Where(o => employeeIds.Contains(o.EmployeeId) && o.StartsOn <= upTo)
            .GroupBy(o => o.EmployeeId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EmployeeShiftOverride>)g.ToList());
        return Task.FromResult(new EmployeeWorkScheduleLookup(grouped, overrides, _shifts));
    }
}
