using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public sealed class EmployeeWorkScheduleProvider(IEmployeeWorkScheduleRepository repository, IShiftRepository shifts)
    : IEmployeeWorkScheduleProvider
{
    public async Task<EmployeeWorkScheduleLookup> LoadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)
    {
        if (employeeIds.Count == 0)
            return EmployeeWorkScheduleLookup.Empty;

        var rows = await repository.ListForEmployeesAsync(tenantId, employeeIds, upTo, ct);
        // Everything that starts by upTo, including overrides that already ended: callers look at past dates too.
        var overrides = await shifts.ListOverridesAsync(tenantId, employeeIds, upTo, ct);
        return await BuildAsync(tenantId, rows, overrides, shifts, ct);
    }

    /// <summary>Groups already loaded rows and adds the hours of every shift they point to.</summary>
    public static async Task<EmployeeWorkScheduleLookup> BuildAsync(
        Guid tenantId, IReadOnlyList<EmployeeWorkSchedule> rows, IReadOnlyList<EmployeeShiftOverride> overrides,
        IShiftRepository shifts, CancellationToken ct)
    {
        var shiftIds = rows.Select(r => r.ShiftId).Concat(overrides.Select(o => o.ShiftId)).OfType<Guid>().Distinct().ToList();
        // People without shifts cost no extra query.
        var definitions = shiftIds.Count == 0
            ? new Dictionary<Guid, ShiftDefinition>()
            : await shifts.ListDefinitionsAsync(tenantId, shiftIds, ct);

        return new EmployeeWorkScheduleLookup(
            rows.GroupBy(r => r.EmployeeId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<EmployeeWorkSchedule>)g.ToList()),
            overrides.GroupBy(o => o.EmployeeId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<EmployeeShiftOverride>)g.ToList()),
            definitions);
    }
}
