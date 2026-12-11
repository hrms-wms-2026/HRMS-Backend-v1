using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

/// <summary>In-memory IEmployeeWorkScheduleProvider for reader tests. With no versions added every
/// employee falls back to their legal entity, exactly as before employee schedules existed.</summary>
internal sealed class FakeWorkScheduleProvider : IEmployeeWorkScheduleProvider
{
    private readonly List<EmployeeWorkSchedule> _versions = [];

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
        return Task.FromResult(new EmployeeWorkScheduleLookup(grouped));
    }
}
