using System.Text.Json;
using ONEVO.Application.Features.Leave.Policy.Commands.Common;
using ONEVO.Application.Features.Leave.Policy.Commands.CreateLeavePolicy;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Type.Commands.CreateLeaveType;
using ONEVO.Application.Features.Leave.Type.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Type.Services;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Features.Leave.Common;

namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.TimeOff;

/// <summary>Applies a <c>time_off_policy</c> template (MTG-02): creates its leave types and policies
/// through the same leave services the Time Off settings screens use. A leave type whose code already
/// exists is skipped with its policies; a policy whose name is taken is skipped. Every skip is a warning.</summary>
public sealed class TimeOffPolicyTemplateExecutor : IConfigurationTemplateExecutor
{
    private readonly LeaveTypeCreationService _leaveTypeCreation;
    private readonly LeavePolicyCreationService _leavePolicyCreation;
    private readonly ILeaveTypeRepository _leaveTypes;
    private readonly ILegalEntityRepository _legalEntities;

    public TimeOffPolicyTemplateExecutor(
        LeaveTypeCreationService leaveTypeCreation,
        LeavePolicyCreationService leavePolicyCreation,
        ILeaveTypeRepository leaveTypes,
        ILegalEntityRepository legalEntities)
    {
        _leaveTypeCreation = leaveTypeCreation;
        _leavePolicyCreation = leavePolicyCreation;
        _leaveTypes = leaveTypes;
        _legalEntities = legalEntities;
    }

    public string TemplateType => ConfigurationTemplate.TypeTimeOffPolicy;

    public Task<IReadOnlyList<string>> ValidatePayloadAsync(string payloadJson, CancellationToken ct = default) =>
        Task.FromResult(Validate(payloadJson));

    private static IReadOnlyList<string> Validate(string payloadJson)
    {
        TimeOffPolicyTemplatePayloadV1 payload;
        try
        {
            payload = TimeOffPolicyTemplatePayloadV1.Parse(payloadJson);
        }
        catch (JsonException ex)
        {
            return [$"payload_json is not a valid time_off_policy payload: {ex.Message}"];
        }

        var errors = new List<string>();
        if (payload.SchemaVersion != TimeOffPolicyTemplatePayloadV1.CurrentSchemaVersion)
            errors.Add($"schema_version must be {TimeOffPolicyTemplatePayloadV1.CurrentSchemaVersion}.");
        if (payload.LeaveTypes is not { Count: > 0 })
        {
            errors.Add("leave_types must list at least one time off type.");
            return errors;
        }

        var typeValidator = new CreateLeaveTypeCommandValidator();
        var policyValidator = new CreateLeavePolicyCommandValidator();
        var codes = new HashSet<string>(StringComparer.Ordinal);
        var typeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var policyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < payload.LeaveTypes.Count; i++)
        {
            var type = payload.LeaveTypes[i];
            var label = $"leave_types[{i}] ({type?.Code})";
            if (type is null)
            {
                errors.Add($"leave_types[{i}] is empty.");
                continue;
            }

            errors.AddRange(typeValidator.Validate(ToLeaveTypeCommand(type)).Errors.Select(e => $"{label}: {e.ErrorMessage}"));
            if (!string.IsNullOrWhiteSpace(type.Code) && !codes.Add(LeaveTypeCreationService.NormalizeCode(type.Code)))
                errors.Add($"{label}: the code is listed twice.");
            if (!string.IsNullOrWhiteSpace(type.Name) && !typeNames.Add(type.Name.Trim()))
                errors.Add($"{label}: the name is listed twice.");

            if (type.Policies is not { Count: > 0 })
            {
                errors.Add($"{label}: needs at least one policy.");
                continue;
            }

            for (var j = 0; j < type.Policies.Count; j++)
            {
                var policy = type.Policies[j];
                var policyLabel = $"{label} policies[{j}]";
                if (policy is null)
                {
                    errors.Add($"{policyLabel} is empty.");
                    continue;
                }

                errors.AddRange(policyValidator.Validate(ToLeavePolicyCommand(Guid.NewGuid(), policy, []))
                    .Errors.Select(e => $"{policyLabel}: {e.ErrorMessage}"));
                // Policy names are unique across the whole tenant, not per leave type.
                if (!string.IsNullOrWhiteSpace(policy.Name) && !policyNames.Add(policy.Name.Trim()))
                    errors.Add($"{policyLabel}: the policy name is listed twice.");
            }
        }

        return errors;
    }

    public async Task<ConfigurationTemplateExecutionResult> ExecuteAsync(Guid tenantId, string payloadJson, CancellationToken ct)
    {
        var payload = TimeOffPolicyTemplatePayloadV1.Parse(payloadJson);
        var created = new List<string>();
        var warnings = new List<string>();

        // "All employees" = every active company of the tenant.
        var legalEntities = await _legalEntities.ListAccessibleAsync(
            tenantId, Guid.Empty, hasManagementAccess: true, includeInactive: false, ct);
        var assignments = legalEntities
            .Select(le => new LeavePolicyAssignmentInput(LeavePolicyTargetKinds.LegalEntity, le.Id))
            .ToList();
        if (assignments.Count == 0)
            warnings.Add("The tenant has no active company, so the policies were created without assignments.");

        foreach (var type in payload.LeaveTypes)
        {
            var code = LeaveTypeCreationService.NormalizeCode(type.Code);
            if (await _leaveTypes.ExistsByCodeAsync(tenantId, code, excludingLeaveTypeId: null, ct))
            {
                warnings.Add($"Time off type {code} skipped: a time off type with this code already exists (its {type.Policies.Count} polic{(type.Policies.Count == 1 ? "y was" : "ies were")} skipped too).");
                continue;
            }

            var typeResult = await _leaveTypeCreation.CreateAsync(tenantId, ToLeaveTypeCommand(type), ct);
            if (!typeResult.IsSuccess)
            {
                if (typeResult.StatusCode == 409)
                {
                    warnings.Add($"Time off type {code} skipped: {typeResult.Error}");
                    continue;
                }
                throw new ConfigurationTemplateExecutionException($"Time off type {code} could not be created: {typeResult.Error}");
            }

            var leaveTypeId = typeResult.Value!.Id;
            created.Add($"Time off type {code} ({type.Name.Trim()})");

            foreach (var policy in type.Policies)
            {
                var policyName = policy.Name.Trim();
                var policyResult = await _leavePolicyCreation.CreateAsync(
                    tenantId, actorId: null, ToLeavePolicyCommand(leaveTypeId, policy, assignments), ct);

                if (!policyResult.IsSuccess)
                {
                    if (policyResult.StatusCode == 409)
                    {
                        warnings.Add($"Time off policy \"{policyName}\" skipped: {policyResult.Error}");
                        continue;
                    }
                    throw new ConfigurationTemplateExecutionException($"Time off policy \"{policyName}\" could not be created: {policyResult.Error}");
                }

                if (policyResult.Value!.PolicyId is null)
                {
                    warnings.Add($"Time off policy \"{policyName}\" skipped: a company already has another policy for this time off type.");
                    continue;
                }

                created.Add($"Time off policy \"{policyName}\" for {code}");
            }
        }

        return new ConfigurationTemplateExecutionResult(created, warnings);
    }

    private static CreateLeaveTypeCommand ToLeaveTypeCommand(TimeOffTemplateLeaveType type) => new(
        Name: type.Name,
        Code: type.Code,
        Description: type.Description,
        Color: type.Color,
        IsPaid: type.IsPaid,
        ApplicableGender: type.ApplicableGender,
        RequiresDocument: type.RequiresDocument,
        DocumentRequiredAfterHours: type.DocumentRequiredAfterHours,
        AcceptedDocumentTypes: type.AcceptedDocumentTypes?.ToArray() ?? [],
        Icon: type.Icon);

    private static CreateLeavePolicyCommand ToLeavePolicyCommand(
        Guid leaveTypeId, TimeOffTemplatePolicy policy, IReadOnlyList<LeavePolicyAssignmentInput> assignments) => new(
        LeaveTypeId: leaveTypeId,
        Name: policy.Name,
        Description: policy.Description,
        Rules: new LeavePolicyRulesInput(
            policy.AmountHours,
            policy.AmountPeriod,
            policy.CarryForwardCapHours,
            policy.CarryForwardExpiryMonths,
            policy.EligibleFrom,
            policy.EligibleAfterMonths,
            policy.MinimumNoticeDays,
            policy.MinRequestHours,
            policy.MaxRequestHours,
            policy.MaxTeamAbsencePercent,
            policy.ApprovalMode,
            Blackouts: [],
            // A platform template knows no people: requests go to each employee's usual approver.
            Approvers: []),
        Assignments: assignments,
        ReplaceConflicts: false);
}
