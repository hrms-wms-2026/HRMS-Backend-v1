using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>A department, position or capacity change HR asked for while fixing an import. It is staged: nothing in the
/// live organization changes until the import is confirmed and the job publishes it.</summary>
public class BulkOnboardingOrgProposal : BaseEntity
{
    public Guid BatchId { get; set; }
    public string ProposalType { get; set; } = BulkOnboardingProposalType.CreateDepartment;
    public string Status { get; set; } = BulkOnboardingProposalStatus.Staged;
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    /// <summary>For a new position: an existing department, or <see cref="DepartmentProposalId"/> for a staged one.</summary>
    public Guid? DepartmentId { get; set; }
    public Guid? DepartmentProposalId { get; set; }
    public Guid? ParentDepartmentId { get; set; }
    public Guid? ReportsToPositionId { get; set; }
    /// <summary>For a capacity change: the live position.</summary>
    public Guid? PositionId { get; set; }
    public int? Capacity { get; set; }
    /// <summary>The live capacity when the change was staged. A different value at publish time makes it stale.</summary>
    public int? BaselineCapacity { get; set; }
    /// <summary>The live department or position once published.</summary>
    public Guid? PublishedId { get; set; }
    public string? ErrorMessage { get; set; }
    public Guid RequestedById { get; set; }
}

public static class BulkOnboardingProposalType
{
    public const string CreateDepartment = "create_department";
    public const string CreatePosition = "create_position";
    public const string IncreaseCapacity = "increase_capacity";
}

public static class BulkOnboardingProposalStatus
{
    public const string Staged = "staged";
    public const string Published = "published";
    public const string Failed = "failed";
    public const string Removed = "removed";
}
