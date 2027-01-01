using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>What one uploaded file says about one person, plus the edits made to it in the app. The *Encrypted columns
/// hold JSON encrypted with IEncryptionService: a roster can contain bank and contact details in any column.</summary>
public class BulkOnboardingRevisionRow : BaseEntity
{
    public Guid BatchId { get; set; }
    public Guid RevisionId { get; set; }
    /// <summary>Null while the file row could not be tied to one person of the run (needs a decision by HR).</summary>
    public Guid? RecordId { get; set; }
    /// <summary>1-based position among the file's employee rows.</summary>
    public int RowNumber { get; set; }
    /// <summary>1-based row in the sheet itself, for "row 14 in your file" messages.</summary>
    public int SheetRowNumber { get; set; }
    public string CellsEncrypted { get; set; } = string.Empty;
    public string? EditsEncrypted { get; set; }
    public string? ValuesEncrypted { get; set; }
    public string? DifferencesEncrypted { get; set; }
    public string IssuesJson { get; set; } = "[]";
    /// <summary>The row matched nobody while earlier people of the run are still unresolved: HR says whether it is one of
    /// them or someone new. Never guessed from a name.</summary>
    public bool LinkReviewRequired { get; set; }
    public string Classification { get; set; } = BulkOnboardingClassification.Pending;
}

public static class BulkOnboardingClassification
{
    public const string Pending = "pending";
    public const string ReadyNew = "ready_new";
    public const string Identical = "identical";
    public const string Differences = "differences";
    public const string Unresolved = "unresolved";
}
