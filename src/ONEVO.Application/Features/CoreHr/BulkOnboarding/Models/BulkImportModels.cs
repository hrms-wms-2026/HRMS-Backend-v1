using System.Text.Json;
using System.Text.Json.Serialization;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;

public static class BulkImportJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Read<T>(string? json) where T : new() =>
        string.IsNullOrEmpty(json) ? new T() : JsonSerializer.Deserialize<T>(json, Options) ?? new T();
}

/// <summary>How one column of the file is used: a field key, or null to ignore it.</summary>
public sealed record BulkImportColumnMapping(int Index, string? FieldKey);

/// <summary>Choices made in Import options. Defaults only fill blanks of new employees; they never touch an existing one.</summary>
public sealed class BulkImportOptions
{
    /// <summary>Date field key to dmy, mdy or ymd. A field not listed uses the format detected from its column.</summary>
    public Dictionary<string, string> DateFormats { get; set; } = [];
    public string? DefaultEmploymentType { get; set; }
    public Guid? DefaultWorkModeId { get; set; }
    public Guid? DefaultChecklistTemplateId { get; set; }
}

public static class BulkImportValueSource
{
    public const string File = "file";
    public const string Edit = "edit";
    public const string Default = "default";
    public const string Derived = "derived";
}

/// <param name="Raw">The text as written in the file or typed by HR.</param>
/// <param name="Value">The stored form: ISO date, option code, record id, or a staged reference
/// (<see cref="BulkImportRef"/>). Null when <paramref name="Raw"/> could not be understood.</param>
/// <param name="Display">What people read, for example the department name behind an id.</param>
public sealed record BulkImportFieldValue(string? Raw, string? Value, string? Display, string Source);

/// <summary>One change made in the app. <see cref="Value"/> null removes the value the file supplied.</summary>
public sealed record BulkImportFieldEdit(string? Value, string? PreviousDisplay, Guid EditedById, DateTimeOffset EditedAt);

/// <summary>References inside staged values: a live id is a plain GUID, a staged department or position is
/// "proposal:id", another person of the same run is "record:id".</summary>
public static class BulkImportRef
{
    private const string ProposalPrefix = "proposal:";
    private const string RecordPrefix = "record:";

    public static string Proposal(Guid id) => ProposalPrefix + id;
    public static string Record(Guid id) => RecordPrefix + id;
    public static bool IsLive(string? value, out Guid id) => Guid.TryParse(value, out id);
    public static bool IsProposal(string? value, out Guid id) => TryPrefixed(value, ProposalPrefix, out id);
    public static bool IsRecord(string? value, out Guid id) => TryPrefixed(value, RecordPrefix, out id);
    public static bool IsReference(string? value) =>
        IsLive(value, out _) || IsProposal(value, out _) || IsRecord(value, out _);

    private static bool TryPrefixed(string? value, string prefix, out Guid id)
    {
        id = Guid.Empty;
        return value is not null && value.StartsWith(prefix, StringComparison.Ordinal)
            && Guid.TryParse(value.AsSpan(prefix.Length), out id);
    }
}

/// <param name="Blocking">False for a note that does not stop the person from being onboarded.</param>
public sealed record BulkImportIssue(
    string Code, string? FieldKey, string Message, bool Blocking = true, string? RelatedId = null);

public static class BulkImportIssueCodes
{
    public const string RequiredValueMissing = "REQUIRED_VALUE_MISSING";
    public const string EmailInvalid = "EMAIL_INVALID";
    public const string EmployeeNumberInvalid = "EMPLOYEE_NO_INVALID";
    public const string DuplicateFileIdentity = "DUPLICATE_FILE_IDENTITY";
    public const string IdentityConflict = "IDENTITY_CONFLICT";
    public const string DraftConflict = "DRAFT_CONFLICT";
    /// <summary>A corrected file has a person nobody could match while earlier ones are still unresolved.</summary>
    public const string LinkReview = "LINK_REVIEW";
    public const string DateInvalid = "DATE_INVALID";
    public const string DateAmbiguous = "DATE_AMBIGUOUS";
    public const string FieldTypeInvalid = "FIELD_TYPE_INVALID";
    public const string OptionNotFound = "OPTION_NOT_FOUND";
    public const string DepartmentNotFound = "DEPARTMENT_NOT_FOUND";
    public const string PositionNotFound = "POSITION_NOT_FOUND";
    public const string PositionDepartmentMismatch = "POSITION_DEPARTMENT_MISMATCH";
    public const string PositionCapacity = "POSITION_CAPACITY";
    public const string PositionApprovalRequired = "POSITION_APPROVAL_REQUIRED";
    public const string ManagerNotFound = "MANAGER_NOT_FOUND";
    public const string ManagerRequired = "MANAGER_REQUIRED";
    public const string ManagerSelf = "MANAGER_SELF";
    public const string ManagerCycle = "MANAGER_CYCLE";
    public const string ManagerUnavailable = "MANAGER_UNAVAILABLE";
    public const string ChecklistNotApplicable = "CHECKLIST_NOT_APPLICABLE";
    public const string FieldForbidden = "FIELD_FORBIDDEN";
    public const string RowProcessFailed = "ROW_PROCESS_FAILED";
    public const string DependencyFailed = "DEPENDENCY_FAILED";
    public const string ApprovalStale = "APPROVAL_STALE";
    public const string SeatUnavailable = "SEAT_UNAVAILABLE";
}

/// <summary>The four groups the Validate step shows its problems under.</summary>
public static class BulkImportIssueGroups
{
    public const string MissingDetails = "missing_details";
    public const string UnknownManager = "unknown_manager";
    public const string OrganizationSetup = "organization_setup";
    public const string InvalidData = "invalid_data";

    public static string For(string code) => code switch
    {
        BulkImportIssueCodes.RequiredValueMissing => MissingDetails,
        BulkImportIssueCodes.ManagerNotFound or BulkImportIssueCodes.ManagerRequired or BulkImportIssueCodes.ManagerSelf
            or BulkImportIssueCodes.ManagerCycle or BulkImportIssueCodes.ManagerUnavailable
            or BulkImportIssueCodes.DependencyFailed => UnknownManager,
        BulkImportIssueCodes.DepartmentNotFound or BulkImportIssueCodes.PositionNotFound
            or BulkImportIssueCodes.PositionDepartmentMismatch or BulkImportIssueCodes.PositionCapacity
            or BulkImportIssueCodes.ChecklistNotApplicable => OrganizationSetup,
        _ => InvalidData,
    };
}

/// <summary>One field of an existing employee whose file value differs from the system value.</summary>
/// <param name="CanApply">False when this screen may not change the field; <paramref name="Reason"/> says why.</param>
public sealed record BulkImportDifference(
    string FieldKey, string? CurrentValue, string? CurrentDisplay, string? ProposedValue, string? ProposedDisplay,
    string Source, bool CanApply, string? Reason);
