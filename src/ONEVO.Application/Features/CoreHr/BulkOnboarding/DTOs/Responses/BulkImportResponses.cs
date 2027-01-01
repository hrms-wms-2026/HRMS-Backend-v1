using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;

public sealed record BulkImportRunListResponse(
    IReadOnlyList<BulkImportRunListItem> Items, int Total, int Page, int PageSize, BulkImportTabCounts Counts);

/// <summary>Enough for a caller to go on to the next step; the screens then load what they show.</summary>
public sealed record BulkImportRunRef(Guid Id, int? RunNumber, int RevisionNumber, int EditVersion, string CurrentStep, string Status);

public sealed record BulkImportRevisionResponse(
    int RevisionNumber, string UploadMode, string Status, string FileName, long FileSizeBytes, string FileFormat, int FileRowCount,
    int ReadyNewCount, int IdenticalCount, int DifferenceCount, int UnresolvedCount, int CreatedEmployeeCount,
    int UpdatedEmployeeCount, bool OriginalAvailable, string UploadedByName, DateTimeOffset UploadedAt);

public sealed record BulkImportStatusCounts(
    int Total, int Ready, int Unresolved, int Existing, int Onboarded, int Waiting, int Failed, int Processing,
    int NeedsReview, int Approved, int Updated);

public sealed record BulkImportRunResponse(
    Guid Id, int? RunNumber, Guid LegalEntityId, string FileName, string Status, string CurrentStep, int RevisionNumber, int EditVersion,
    BulkImportStatusCounts Counts, string CreatedByName, DateTimeOffset CreatedAt, DateTimeOffset LastActivityAt,
    DateTimeOffset? CompletedAt, DateTimeOffset? ArchivedAt, string? ArchivedByName, IReadOnlyList<BulkImportRevisionResponse> Revisions,
    IReadOnlyList<BulkImportProposalResponse> OrgProposals, IReadOnlyDictionary<string, int> IssueGroups);

public sealed record BulkImportFieldResponse(
    string Key, string Label, string Category, string DataType, bool Required, bool Sensitive);

/// <param name="Samples">Up to five values of the column; hidden ones are masked.</param>
/// <param name="DetectedDateFormat">What the column's dates look like together: dmy, mdy, ymd, ambiguous, mixed or none.</param>
public sealed record BulkImportColumnResponse(
    int Index, string Header, IReadOnlyList<string> Samples, string? FieldKey, string? SuggestedFieldKey, bool IsMetadata,
    string DetectedDateFormat, string? DateExample);

public sealed record BulkImportMappingResponse(
    int RevisionNumber, int EditVersion, string FileName, long FileSizeBytes, IReadOnlyList<string> SheetNames, string? SheetName,
    int HeaderRow, int RowCount, IReadOnlyList<BulkImportColumnResponse> Columns,
    IReadOnlyList<IReadOnlyList<string>> PreviewRows, BulkImportOptions Options,
    IReadOnlyList<BulkImportFieldResponse> Fields, bool Saved, bool Frozen, bool DetectDifferences);

public sealed record BulkImportTemplateResponse(
    Guid Id, string Name, IReadOnlyDictionary<string, string?> Mapping, BulkImportOptions Options, DateTimeOffset CreatedAt);

public sealed record BulkImportIssueResponse(
    string Code, string Group, string? FieldKey, string? FieldLabel, string Message, bool Blocking, string? RelatedId);

public sealed record BulkImportRecordListItem(
    Guid Id, int RowNumber, string? Name, string? WorkEmail, string? EmployeeNumber, string Status, string UpdateStatus,
    string? Department, string? Position, string? Manager, IReadOnlyList<BulkImportIssueResponse> Issues, string? ErrorMessage,
    Guid? EmployeeId, int RevisionNumber, int DifferenceCount, DateTimeOffset? OnboardedAt, DateTimeOffset? EmployeeUpdatedAt,
    DateTimeOffset? LastActivityAt);

public sealed record BulkImportRecordListResponse(
    IReadOnlyList<BulkImportRecordListItem> Items, int Total, int Page, int PageSize, BulkImportStatusCounts Counts,
    IReadOnlyDictionary<string, int> IssueGroups, int EditVersion);

/// <param name="Value">What an editor starts from. Empty for a hidden value, which <paramref name="Display"/> shows masked.</param>
/// <param name="Original">What the file says, when the value was edited here.</param>
public sealed record BulkImportFieldValueResponse(
    string Key, string Label, string Category, string DataType, bool Required, string? Value, string? Display, string? Source,
    string? Original, bool Editable, string? LockedReason, string? CurrentDisplay, bool Mapped);

public sealed record BulkImportDifferenceResponse(
    string FieldKey, string FieldLabel, string? CurrentDisplay, string? ProposedDisplay, string Source, bool CanApply,
    string? Reason, string Decision);

public sealed record BulkImportRecordResponse(
    BulkImportRecordListItem Record, IReadOnlyList<BulkImportFieldValueResponse> Fields,
    IReadOnlyList<BulkImportDifferenceResponse> Differences, IReadOnlyList<BulkImportLinkCandidate> LinkCandidates, int EditVersion);

/// <summary>An earlier, unresolved person that an unmatched row of a corrected file might be.</summary>
public sealed record BulkImportLinkCandidate(Guid RecordId, int RowNumber, string? Name, string? WorkEmail);

public sealed record BulkImportProposalResponse(
    Guid Id, string Type, string Status, string Name, string? Code, string? DepartmentRef, string? DepartmentName, Guid? PositionId,
    int? Capacity, int? BaselineCapacity, string? ErrorMessage, int PeopleCount);

/// <param name="Available">Free places of a position. Negative when more people hold it than it has places for.</param>
public sealed record BulkImportOption(string Value, string Label, string? Detail, string? ParentValue, bool Staged, int? Available, int? Capacity);

public sealed record BulkImportOptionsResponse(
    IReadOnlyList<BulkImportOption> Departments, IReadOnlyList<BulkImportOption> Positions, IReadOnlyList<BulkImportOption> WorkModes,
    IReadOnlyList<BulkImportOption> EmploymentTypes, IReadOnlyList<BulkImportOption> Checklists,
    IReadOnlyList<BulkImportOption> Genders, bool CanManageOrganization);

/// <param name="Kind">existing, new or updated.</param>
public sealed record BulkImportHierarchyNode(
    string Id, string? ParentId, string Kind, Guid? RecordId, Guid? EmployeeId, string Name, string? Position, string? Department,
    string? WorkEmail, string? ManagerName, int DifferenceCount, bool NeedsReview);

public sealed record BulkImportHierarchyResponse(
    IReadOnlyList<BulkImportHierarchyNode> Nodes, int NewCount, int UpdateCount, int UnresolvedCount, int NeedsReviewCount, int EditVersion);

public sealed record BulkImportSeatCheck(string Status, int? Available, int Needed);

public sealed record BulkImportPreflightResponse(
    Guid? PlanId, DateTimeOffset? ExpiresAt, int CreateCount, int UpdateEmployeeCount, int UpdateFieldCount, int UnchangedCount,
    int KeptCount, int UnresolvedCount, int NeedsReviewCount, int NeedsApprovalCount, BulkImportSeatCheck Seats,
    IReadOnlyList<BulkImportProposalResponse> OrgChanges, IReadOnlyList<string> Warnings, string? BlockedReason);

public sealed record BulkImportJobActionResponse(
    Guid Id, string Type, string Status, Guid? RecordId, Guid? EmployeeId, string Name, string? Detail, string? Message,
    DateTimeOffset? CompletedAt);

public sealed record BulkImportJobResponse(
    Guid Id, string Status, int RevisionNumber, int Total, int Finished, int CreatesTotal, int Created, int UpdatesTotal, int Updated,
    int OrgChangesTotal, int OrgChangesDone, int Failed, int Waiting, int Retained, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt, IReadOnlyList<BulkImportJobActionResponse> Actions);

public sealed record BulkImportEventResponse(
    Guid Id, string EventType, string Summary, int? RevisionNumber, Guid? RecordId, string ActorName, DateTimeOffset CreatedAt);

public sealed record BulkImportFile(byte[] Content, string ContentType, string FileName);
