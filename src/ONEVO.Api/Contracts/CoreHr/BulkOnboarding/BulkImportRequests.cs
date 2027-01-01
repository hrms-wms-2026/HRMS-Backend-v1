using ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;

namespace ONEVO.Api.Contracts.CoreHr.BulkOnboarding;

public sealed class UploadBulkImportRequest
{
    public IFormFile? File { get; set; }
    public Guid LegalEntityId { get; set; }
    public string? SheetName { get; set; }
    public int? HeaderRow { get; set; }
}

public sealed class UploadBulkImportRevisionRequest
{
    public IFormFile? File { get; set; }
    public string? SheetName { get; set; }
    public int? HeaderRow { get; set; }
    /// <summary>full_roster, unresolved_only or other.</summary>
    public string? UploadMode { get; set; }
    public bool ReuseMapping { get; set; } = true;
    /// <summary>dmy, mdy or ymd; empty keeps the previous file's formats.</summary>
    public string? DateFormat { get; set; }
    public bool DetectDifferences { get; set; } = true;
    public int? ExpectedVersion { get; set; }
}

public sealed class ReplaceBulkImportSourceRequest
{
    /// <summary>Leave out to read the same file again from another sheet or header row.</summary>
    public IFormFile? File { get; set; }
    public string? SheetName { get; set; }
    public int? HeaderRow { get; set; }
    public int? ExpectedVersion { get; set; }
}

public sealed record SaveBulkImportMappingRequest(
    IReadOnlyList<BulkImportColumnMapping> Mapping, BulkImportOptions Options, bool Validate, int? ExpectedVersion);

public sealed record SaveBulkImportTemplateRequest(
    string Name, IReadOnlyList<BulkImportColumnMapping> Mapping, BulkImportOptions Options, bool Replace = false);

public sealed record EditBulkImportRecordsRequest(
    IReadOnlyList<Guid> RecordIds, Dictionary<string, string?> Changes, int? ExpectedVersion);

/// <param name="SameAsRecordId">The earlier person this row is; empty when they are new.</param>
public sealed record LinkBulkImportRecordRequest(Guid? SameAsRecordId, int? ExpectedVersion);

public sealed record DecideBulkImportDifferencesRequest(IReadOnlyList<BulkImportDecisionInput> Decisions, int? ExpectedVersion);

public sealed record StageBulkImportOrgChangeRequest(
    string Type, string? Name, string? Code, string? DepartmentRef, Guid? ParentDepartmentId, Guid? ReportsToPositionId,
    Guid? PositionId, int? Capacity, IReadOnlyList<Guid>? ApplyToRecordIds, int? ExpectedVersion);

public sealed record SetBulkImportStepRequest(string Step);

public sealed record PreflightBulkImportRequest(int? ExpectedVersion);

public sealed record FinalizeBulkImportRequest(Guid PlanId, bool AcknowledgeCreates, bool AcknowledgeUpdates);

public sealed record ArchiveBulkImportRequest(bool AcknowledgeUnresolved);

public sealed record BulkImportJobStartedResponse(Guid JobId);
