using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>Shifts, their dated hours, dated exceptions and the change history. Reads are untracked; Add/Update/Remove
/// stage a change and <see cref="SaveChangesAsync"/> saves everything staged on the shared DbContext.</summary>
public interface IShiftRepository
{
    /// <summary>Every shift of a legal entity, active or not.</summary>
    Task<IReadOnlyList<ShiftDefinition>> ListAsync(Guid tenantId, Guid legalEntityId, CancellationToken ct);

    Task<Dictionary<Guid, ShiftDefinition>> ListDefinitionsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> shiftIds, CancellationToken ct);

    /// <summary>Temporary shifts and one-day changes that start on or before <paramref name="upTo"/>, including ended ones.</summary>
    Task<IReadOnlyList<EmployeeShiftOverride>> ListOverridesAsync(
        Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct);

    /// <summary>Employees of the legal entity who have not left, by name. <paramref name="employeeIds"/> limits the list.</summary>
    Task<IReadOnlyList<ShiftPerson>> ListPeopleAsync(
        Guid tenantId, Guid legalEntityId, IReadOnlyCollection<Guid>? employeeIds, CancellationToken ct);

    /// <summary>Per shift, the employees who have it on <paramref name="from"/> or on any later date.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlySet<Guid>>> ListEmployeesOnShiftsAsync(
        Guid tenantId, IReadOnlyCollection<Guid> shiftIds, DateOnly from, CancellationToken ct);

    /// <summary>True when the employee has a regular shift, a temporary shift or a one-day change on <paramref name="from"/>
    /// or later.</summary>
    Task<bool> IsOnShiftAsync(Guid tenantId, Guid employeeId, DateOnly from, CancellationToken ct);

    /// <summary>One employee's history, newest first, with the name of whoever made each change.</summary>
    Task<IReadOnlyList<ShiftHistoryRow>> ListChangesAsync(Guid tenantId, Guid employeeId, int take, CancellationToken ct);

    /// <summary>Makes every other schedule change in this legal entity wait until the open transaction ends.</summary>
    Task LockAsync(Guid legalEntityId, CancellationToken ct);

    void Add(Shift shift);
    void Update(Shift shift);
    void Add(ShiftTime time);
    void Update(ShiftTime time);
    void Remove(ShiftTime time);
    void Add(EmployeeWorkSchedule version);
    void Update(EmployeeWorkSchedule version);
    void Remove(EmployeeWorkSchedule version);
    void Add(EmployeeShiftOverride shiftOverride);
    void Update(EmployeeShiftOverride shiftOverride);
    void Remove(EmployeeShiftOverride shiftOverride);
    void Add(ShiftAssignmentChange change);

    /// <summary>A duplicate name or date surfaces as UniqueConstraintConflictException.</summary>
    Task<int> SaveChangesAsync(CancellationToken ct);
}

public sealed record ShiftPerson(
    Guid Id, Guid UserId, string Name, string EmployeeNumber, Guid? DepartmentId, string? Department, Guid? PositionId,
    Guid? AvatarFileId, DateOnly HireDate, DateOnly? TerminationDate)
{
    public bool IsEmployedOn(DateOnly date) => date >= HireDate && (TerminationDate is not { } end || date <= end);
}

public sealed record ShiftHistoryRow(ShiftAssignmentChange Change, string ChangedBy);
