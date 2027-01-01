namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;

/// <param name="Ref">A live id, or a "proposal:id" reference for one staged in this import.</param>
public sealed record BulkImportDepartment(string Ref, string Name, string? Code, bool Staged);

/// <param name="Occupied">Places taken now, including people who have been invited but not joined yet.</param>
public sealed record BulkImportPosition(
    string Ref, string Name, string? Code, string? DepartmentRef, Guid? ReportsToPositionId, int Capacity, int Occupied,
    bool RequiresApproval, bool Staged)
{
    public int Available => Math.Max(0, Capacity - Occupied);
}

public sealed record BulkImportChoice(string Value, string Name);

public sealed record BulkImportChecklist(Guid Id, string Name, Guid? DepartmentId, Guid? PositionId);

/// <param name="HasActivePosition">False for someone invited who has not accepted yet, and for someone who left.</param>
public sealed record BulkImportEmployee(
    Guid Id, Guid UserId, Guid? LegalEntityId, string FirstName, string LastName, string Email, string EmployeeNumber,
    string? Phone, DateOnly? DateOfBirth, string? Gender, Guid? PositionId, Guid? ReportsToEmployeeId, Guid? WorkModeId,
    int EmploymentTypeId, DateOnly HireDate, bool HasActivePosition, bool HasLeft)
{
    public string FullName => $"{FirstName} {LastName}".Trim();
}

/// <summary>The live company data one evaluation checks against, read once so 200 rows cost the same few queries as
/// one. Staged organization changes are already laid over it.</summary>
public sealed class BulkImportReferenceData
{
    public Guid LegalEntityId { get; init; }
    public IReadOnlyList<BulkImportDepartment> Departments { get; init; } = [];
    public IReadOnlyList<BulkImportPosition> Positions { get; init; } = [];
    public IReadOnlyList<BulkImportChoice> WorkModes { get; init; } = [];
    /// <summary>Value is the code, Name the label people read.</summary>
    public IReadOnlyList<BulkImportChoice> EmploymentTypes { get; init; } = [];
    public IReadOnlyDictionary<int, string> EmploymentTypeCodes { get; init; } = new Dictionary<int, string>();
    public IReadOnlyList<BulkImportChecklist> Checklists { get; init; } = [];
    /// <summary>Everyone in the tenant: an employee number is unique across all its companies.</summary>
    public IReadOnlyList<BulkImportEmployee> Employees { get; init; } = [];
    /// <summary>Saved address, bank and emergency contact values by employee, for the matched employees only.</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyDictionary<string, string>> Profiles { get; init; } =
        new Dictionary<Guid, IReadOnlyDictionary<string, string>>();
    /// <summary>Work emails (lower case) of unfinished onboarding drafts that do not belong to this import.</summary>
    public IReadOnlySet<string> OtherDraftEmails { get; init; } = new HashSet<string>();
}
