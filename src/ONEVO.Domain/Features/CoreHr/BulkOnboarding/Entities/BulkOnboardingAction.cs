using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>One step of a job: publish one organization change, onboard one person, or update one employee. The outcome
/// is written as soon as the step ends, so a stopped job continues after the last finished step.</summary>
public class BulkOnboardingAction : BaseEntity
{
    public Guid BatchId { get; set; }
    public Guid JobId { get; set; }
    public Guid? RecordId { get; set; }
    public Guid? ProposalId { get; set; }
    public string ActionType { get; set; } = BulkOnboardingActionType.CreateEmployee;
    public string Status { get; set; } = BulkOnboardingActionStatus.Queued;
    /// <summary>Order of work: organization changes, then managers before the people who report to them.</summary>
    public int Sequence { get; set; }
    public Guid? EmployeeId { get; set; }
    public string? ResultCode { get; set; }
    public string? Message { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public static class BulkOnboardingActionType
{
    public const string PublishOrgChange = "publish_org_change";
    public const string CreateEmployee = "create_employee";
    public const string UpdateEmployee = "update_employee";
}

public static class BulkOnboardingActionStatus
{
    public const string Queued = "queued";
    public const string Processing = "processing";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string WaitingForSeat = "waiting_for_seat";
    public const string WaitingForPositionApproval = "waiting_for_position_approval";
    public const string WaitingForDependency = "waiting_for_dependency";
    public const string NeedsReview = "needs_review";
}
