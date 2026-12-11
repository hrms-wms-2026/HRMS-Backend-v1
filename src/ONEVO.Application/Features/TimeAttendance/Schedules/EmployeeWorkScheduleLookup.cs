using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public sealed class EmployeeWorkScheduleLookup
{
    private static readonly IReadOnlyList<EmployeeWorkSchedule> NoVersions = [];

    private readonly IReadOnlyDictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> _byEmployee;

    public EmployeeWorkScheduleLookup(IReadOnlyDictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>> byEmployee)
        => _byEmployee = byEmployee;

    public static EmployeeWorkScheduleLookup Empty { get; } =
        new(new Dictionary<Guid, IReadOnlyList<EmployeeWorkSchedule>>());

    public EffectiveWorkSchedule For(Guid employeeId, LegalEntity? legalEntity, DateOnly date) =>
        EmployeeWorkScheduleSelector.Pick(
            _byEmployee.TryGetValue(employeeId, out var versions) ? versions : NoVersions,
            legalEntity,
            date);

    /// <summary>The dates in (<paramref name="from"/>, <paramref name="to"/>] on which the employee's schedule may change
    /// (each version's EffectiveFrom), in order. Between two consecutive dates the schedule from <see cref="For"/> is constant,
    /// so a range can be measured piece by piece instead of day by day.</summary>
    public IReadOnlyList<DateOnly> ChangeDates(Guid employeeId, DateOnly from, DateOnly to) =>
        _byEmployee.TryGetValue(employeeId, out var versions)
            ? versions.Select(v => v.EffectiveFrom).Where(d => d > from && d <= to).Distinct().Order().ToList()
            : [];
}
