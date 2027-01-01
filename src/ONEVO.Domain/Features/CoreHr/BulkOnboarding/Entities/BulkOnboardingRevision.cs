using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.CoreHr.Entities;

/// <summary>One uploaded file of an import run. Revision 1 is the first upload; every corrected file is the next one.</summary>
public class BulkOnboardingRevision : BaseEntity
{
    public Guid BatchId { get; set; }
    public int RevisionNumber { get; set; }
    public string UploadMode { get; set; } = BulkOnboardingUploadMode.Initial;
    public string Status { get; set; } = BulkOnboardingRevisionStatus.Uploaded;
    /// <summary>The stored original. Null when it was never kept (imports made before runs existed, or file storage
    /// was unavailable at upload); the download then says so.</summary>
    public Guid? FileRecordId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public string FileFormat { get; set; } = "csv";
    public string? ChecksumSha256 { get; set; }
    public string SheetNamesJson { get; set; } = "[]";
    public string? SheetName { get; set; }
    /// <summary>1-based row of the sheet that holds the column headers.</summary>
    public int HeaderRowNumber { get; set; } = 1;
    /// <summary>The header texts in column order. A column is always addressed by its position here.</summary>
    public string ColumnsJson { get; set; } = "[]";
    /// <summary>Column position to field key; null means the column is ignored.</summary>
    public string? MappingJson { get; set; }
    /// <summary>Date formats and the defaults for new employees.</summary>
    public string? OptionsJson { get; set; }
    public bool DetectDifferences { get; set; } = true;
    public int FileRowCount { get; set; }
    public int ReadyNewCount { get; set; }
    public int IdenticalCount { get; set; }
    public int DifferenceCount { get; set; }
    public int UnresolvedCount { get; set; }
    public int CreatedEmployeeCount { get; set; }
    public int UpdatedEmployeeCount { get; set; }
    public Guid UploadedById { get; set; }
}

public static class BulkOnboardingRevisionStatus
{
    public const string Uploaded = "uploaded";
    public const string Mapped = "mapped";
    public const string Validated = "validated";
    public const string Frozen = "frozen";
}

public static class BulkOnboardingUploadMode
{
    public const string Initial = "initial";
    public const string FullRoster = "full_roster";
    public const string UnresolvedOnly = "unresolved_only";
    public const string Other = "other";
}
