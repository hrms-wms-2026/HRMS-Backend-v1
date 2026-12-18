using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public sealed class EmployeeWorkScheduleProvider(IEmployeeWorkScheduleRepository repository)
    : IEmployeeWorkScheduleProvider
{
    public async Task<EmployeeWorkScheduleLookup> LoadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)
    {
        if (employeeIds.Count == 0)
            return EmployeeWorkScheduleLookup.Empty;

        var rows = await repository.ListForEmployeesAsync(tenantId, employeeIds, upTo, ct);
        var grouped = rows
            .GroupBy(r => r.EmployeeId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<EmployeeWorkSchedule>)g.ToList());
        return new EmployeeWorkScheduleLookup(grouped);
    }
}
