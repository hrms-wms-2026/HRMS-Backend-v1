using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>One person in an import run. The record keeps its id across every corrected file, so its employee link and
/// outcome survive; what each file said about the person is a <see cref="BulkOnboardingRevisionRow"/>.</summary>
public class BulkOnboardingBatchRow : BaseEntity
{
    public Guid BatchId { get; set; }
    public int RowNumber { get; set; }
    public string RawDataJson { get; set; } = "{}";
    public Guid? ResolvedDepartmentId { get; set; }
    public Guid? ResolvedPositionId { get; set; }
    public Guid? ResolvedReportsToEmployeeId { get; set; }
    public Guid? ResolvedTemplateId { get; set; }
    public Guid? ResolvedWorkModeId { get; set; }
    public string Status { get; set; } = BulkOnboardingBatchRowStatus.PendingMapping;
    public string? ErrorMessage { get; set; }
    public Guid? OnboardingDraftId { get; set; }

    public string RecordStatus { get; set; } = BulkOnboardingRecordStatus.Unresolved;
    public string UpdateStatus { get; set; } = BulkOnboardingUpdateStatus.None;
    /// <summary>The employee this run created, or the existing employee the record was matched to.</summary>
    public Guid? EmployeeId { get; set; }
    /// <summary>Set only when this run created the employee. A matched existing employee never has it.</summary>
    public DateTimeOffset? OnboardedAt { get; set; }
    public DateTimeOffset? EmployeeUpdatedAt { get; set; }
    /// <summary>The newest revision that contains this person.</summary>
    public int LatestRevisionNumber { get; set; }
    // Copied from the staged values so lists can be searched without decrypting every row.
    public string? DisplayName { get; set; }
    public string? WorkEmail { get; set; }
    public string? EmployeeNumber { get; set; }
}

public static class BulkOnboardingRecordStatus
{
    public const string Unresolved = "unresolved";
    public const string Ready = "ready";
    /// <summary>Matched to an employee this run did not create.</summary>
    public const string Existing = "existing";
    public const string Queued = "queued";
    public const string Processing = "processing";
    public const string Onboarded = "onboarded";
    public const string WaitingForSeat = "waiting_for_seat";
    public const string WaitingForPositionApproval = "waiting_for_position_approval";
    public const string WaitingForDependency = "waiting_for_dependency";
    public const string Failed = "failed";
}

public static class BulkOnboardingUpdateStatus
{
    public const string None = "none";
    public const string Identical = "identical";
    public const string NeedsReview = "needs_review";
    public const string Approved = "approved";
    public const string Kept = "kept";
    public const string Queued = "queued";
    public const string Processing = "processing";
    public const string Updated = "updated";
    public const string Failed = "failed";
}

public static class BulkOnboardingBatchRowStatus
{
    public const string PendingMapping = "pending_mapping";
    public const string Valid = "valid";
    public const string Invalid = "invalid";
    public const string DraftCreated = "draft_created";
    public const string DraftFailed = "draft_failed";
    public const string Finalized = "finalized";
    public const string WaitingForSeat = "waiting_for_seat";
    public const string WaitingForPositionApproval = "waiting_for_position_approval";
    public const string FinalizeFailed = "finalize_failed";
}
