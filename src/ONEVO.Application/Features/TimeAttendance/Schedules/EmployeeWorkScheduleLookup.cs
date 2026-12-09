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
}
