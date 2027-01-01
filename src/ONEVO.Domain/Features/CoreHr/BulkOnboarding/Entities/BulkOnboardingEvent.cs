using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>The history of an import: who did what and when. Never holds a roster value, only field names and counts.</summary>
public class BulkOnboardingEvent : BaseEntity
{
    public Guid BatchId { get; set; }
    public int? RevisionNumber { get; set; }
    public Guid? RecordId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public Guid ActorUserId { get; set; }
}

public static class BulkOnboardingEventType
{
    public const string Uploaded = "uploaded";
    public const string SourceChanged = "source_changed";
    public const string Validated = "validated";
    public const string Edited = "edited";
    public const string Linked = "linked";
    public const string Decided = "decided";
    public const string OrgChangeStaged = "org_change_staged";
    public const string OrgChangeRemoved = "org_change_removed";
    public const string RevisionUploaded = "revision_uploaded";
    public const string Confirmed = "confirmed";
    public const string Processed = "processed";
    public const string Downloaded = "downloaded";
    public const string Archived = "archived";
    public const string Restored = "restored";
}
