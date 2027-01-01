using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>One bulk import run: everything that happens to one roster from its first upload, through any number of
/// corrected files (<see cref="BulkOnboardingRevision"/>), to the last employee onboarded.</summary>
public class BulkOnboardingBatch : BaseEntity
{
    public Guid LegalEntityId { get; set; }
    public string? DefaultEmploymentType { get; set; }
    public Guid? DefaultWorkModeId { get; set; }
    public Guid? DefaultChecklistTemplateId { get; set; }
    public string? ColumnMappingJson { get; set; }
    public string? SelectedDraftIdsJson { get; set; }
    /// <summary>HR-applied issue resolutions for this batch. Raw row JSON remains the original upload.</summary>
    public string? ResolutionStateJson { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string Status { get; set; } = BulkOnboardingBatchStatus.MappingPending;
    public int TotalRows { get; set; }
    public int? ValidRows { get; set; }
    public int? InvalidRows { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>The number people see (BI-0048), counted per tenant. Null only for an import made before runs existed
    /// that has not been numbered.</summary>
    public int? RunNumber { get; set; }
    public string RunStatus { get; set; } = BulkOnboardingRunStatus.Draft;
    public string CurrentStep { get; set; } = BulkOnboardingStep.Upload;
    /// <summary>0 = made by the old wizard and not opened since; opening it creates revision 1.</summary>
    public int CurrentRevisionNumber { get; set; }
    /// <summary>Rises with every change to the staged data. A caller that names an older version gets a conflict.</summary>
    public int EditVersion { get; set; }
    public int OnboardedCount { get; set; }
    public int UnresolvedCount { get; set; }
    public int UpdatedEmployeeCount { get; set; }
    public DateTimeOffset LastActivityAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Archiving only hides the run: <see cref="RunStatus"/> is untouched, so restoring needs nothing else.</summary>
    public DateTimeOffset? ArchivedAt { get; set; }
    public Guid? ArchivedById { get; set; }
}

public static class BulkOnboardingRunStatus
{
    public const string Draft = "draft";
    public const string InReview = "in_review";
    public const string Processing = "processing";
    public const string Completed = "completed";
    public const string PartiallyCompleted = "partially_completed";
    public const string Failed = "failed";
}

public static class BulkOnboardingStep
{
    public const string Upload = "upload";
    public const string Map = "map";
    public const string Validate = "validate";
    public const string Hierarchy = "hierarchy";
    public const string Finalize = "finalize";
}

public static class BulkOnboardingBatchStatus
{
    public const string MappingPending = "mapping_pending";
    public const string Validated = "validated";
    public const string DraftCreationPending = "draft_creation_pending";
    public const string DraftsCreated = "drafts_created";
    public const string FinalizePending = "finalize_pending";
    public const string FinalizeCompleted = "finalize_completed";
}
