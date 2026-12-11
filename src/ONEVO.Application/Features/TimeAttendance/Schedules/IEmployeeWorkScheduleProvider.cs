namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public interface IEmployeeWorkScheduleProvider
{
    /// <summary>Loads every schedule version up to <paramref name="upTo"/> for all employees in one query.</summary>
    Task<EmployeeWorkScheduleLookup> LoadAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct);
}
