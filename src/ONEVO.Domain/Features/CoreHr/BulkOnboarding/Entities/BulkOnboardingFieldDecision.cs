using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>HR's choice for one field of an existing employee whose file value differs. Values are kept as hashes: the
/// decision only has to notice that either side changed since it was made. Superseded rows stay as history.</summary>
public class BulkOnboardingFieldDecision : BaseEntity
{
    public Guid BatchId { get; set; }
    public Guid RecordId { get; set; }
    public int RevisionNumber { get; set; }
    public Guid EmployeeId { get; set; }
    public string FieldKey { get; set; } = string.Empty;
    public string CurrentValueHash { get; set; } = string.Empty;
    public string ProposedValueHash { get; set; } = string.Empty;
    /// <summary>file or edit: where the proposed value came from when it was reviewed.</summary>
    public string ValueSource { get; set; } = "file";
    public string Choice { get; set; } = BulkOnboardingDecisionChoice.KeepCurrent;
    public Guid ReviewedById { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
}

public static class BulkOnboardingDecisionChoice
{
    public const string KeepCurrent = "keep_current";
    public const string ApplyProposal = "apply_proposal";
}
