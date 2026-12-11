namespace ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;

/// <summary>
/// Read model for Settings → Reports → Joiners &amp; leavers. Unlike the visibility-scoped employee queries, this
/// returns people in every employment status (former staff included), so callers must apply their own visibility
/// rule before showing a row.
/// </summary>
public interface IEmployeeMovementReadRepository
{
    /// <summary>
    /// Every employee of the legal entity who was or may have been employed at some point in from..to: hired on or
    /// before <paramref name="to"/>, and with no termination date or one on or after <paramref name="from"/>.
    /// Position is the latest primary-employment assignment of any status; Offboarding the latest offboarding record.
    /// </summary>
    Task<IReadOnlyList<EmployeeMovementRecord>> ListAsync(
        Guid tenantId, Guid legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default);
}

public sealed record EmployeeMovementRecord(
    Guid EmployeeId,
    string EmployeeNumber,
    string Name,
    Guid? DepartmentId,
    string? Department,
    string? Position,
    string? EmploymentType,
    int EmploymentStatusId,
    DateOnly HireDate,
    DateOnly? TerminationDate,
    EmployeeMovementOffboarding? Offboarding);

/// <summary>The employee's latest offboarding record.</summary>
public sealed record EmployeeMovementOffboarding(
    string Status, string Reason, DateOnly LastWorkingDate, string? RehireEligibility);
