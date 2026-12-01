using System.Text.Json;
using System.Text.Json.Serialization;

namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.TimeOff;

/// <summary>Payload of a <c>time_off_policy</c> configuration template, schema version 1: leave
/// types, each with one or more policies. Every policy is assigned to all employees (every active
/// legal entity of the tenant). Amounts are hours, notice is days - the same units as the Time Off
/// settings screens.</summary>
public sealed record TimeOffPolicyTemplatePayloadV1(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("leave_types")] IReadOnlyList<TimeOffTemplateLeaveType> LeaveTypes)
{
    public const int CurrentSchemaVersion = 1;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
    };

    /// <summary>Parses the JSON; throws <see cref="JsonException"/> on bad shape or unknown fields.</summary>
    public static TimeOffPolicyTemplatePayloadV1 Parse(string payloadJson) =>
        JsonSerializer.Deserialize<TimeOffPolicyTemplatePayloadV1>(payloadJson, JsonOptions)
        ?? throw new JsonException("The payload is empty.");
}

public sealed record TimeOffTemplateLeaveType(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("color")] string Color,
    [property: JsonPropertyName("icon")] string? Icon,
    [property: JsonPropertyName("is_paid")] bool IsPaid,
    [property: JsonPropertyName("applicable_gender")] string ApplicableGender,
    [property: JsonPropertyName("requires_document")] bool RequiresDocument,
    [property: JsonPropertyName("document_required_after_hours")] decimal? DocumentRequiredAfterHours,
    [property: JsonPropertyName("accepted_document_types")] IReadOnlyList<string>? AcceptedDocumentTypes,
    [property: JsonPropertyName("policies")] IReadOnlyList<TimeOffTemplatePolicy> Policies);

public sealed record TimeOffTemplatePolicy(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("amount_hours")] decimal AmountHours,
    [property: JsonPropertyName("amount_period")] string AmountPeriod,
    [property: JsonPropertyName("carry_forward_cap_hours")] decimal? CarryForwardCapHours,
    [property: JsonPropertyName("carry_forward_expiry_months")] int? CarryForwardExpiryMonths,
    [property: JsonPropertyName("eligible_from")] string EligibleFrom,
    [property: JsonPropertyName("eligible_after_months")] int? EligibleAfterMonths,
    [property: JsonPropertyName("minimum_notice_days")] int MinimumNoticeDays,
    [property: JsonPropertyName("min_request_hours")] decimal MinRequestHours,
    [property: JsonPropertyName("max_request_hours")] decimal? MaxRequestHours,
    [property: JsonPropertyName("max_team_absence_percent")] decimal? MaxTeamAbsencePercent,
    [property: JsonPropertyName("approval_mode")] string ApprovalMode);
