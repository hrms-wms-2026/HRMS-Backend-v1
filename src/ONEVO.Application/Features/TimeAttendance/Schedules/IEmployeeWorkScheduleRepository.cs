using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Schedules;

public interface IEmployeeWorkScheduleRepository
{
    /// <summary>All versions with EffectiveFrom on or before <paramref name="upTo"/>, for the given employees.</summary>
    Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeesAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct);

    Task<IReadOnlyList<EmployeeWorkSchedule>> ListForEmployeeAsync(
        Guid tenantId, Guid employeeId, CancellationToken ct);

    Task<EmployeeWorkSchedule?> GetByIdAsync(Guid tenantId, Guid employeeId, Guid id, CancellationToken ct);

    Task<bool> ExistsOnDateAsync(Guid tenantId, Guid employeeId, DateOnly date, Guid? exceptId, CancellationToken ct);

    /// <summary>Stages the change; callers save through the unit of work.</summary>
    void Add(EmployeeWorkSchedule schedule);

    void Remove(EmployeeWorkSchedule schedule);

    /// <summary>Saves every staged change on the shared DbContext (the version and any staged notification rows
    /// together). A duplicate (tenant, employee, date) surfaces as UniqueConstraintConflictException.</summary>
    Task<int> SaveChangesAsync(CancellationToken ct);
}
