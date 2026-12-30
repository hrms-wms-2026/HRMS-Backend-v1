using System.Text.Json;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.Commands.CreateChecklistTemplate;
using ONEVO.Application.Features.CoreHr.Onboarding.Models;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.Services;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.Checklists;

/// <summary>Applies an <c>onboarding</c> template (MTG-07): creates its onboarding / offboarding
/// checklist templates for every active company of the tenant, validated with the same rules as the
/// checklist builder. A company that already has a template with the same name and type is skipped.
/// Tasks not owned by the employee are assigned to the tenant owner, because starting an offboarding
/// checklist needs a specific person for them; each such assignment is listed in the warnings.</summary>
public sealed class ChecklistTemplatePackExecutor : IConfigurationTemplateExecutor
{
    private readonly IChecklistTemplateRepository _checklistTemplates;
    private readonly ILegalEntityRepository _legalEntities;
    private readonly ITenantOwnerLookup _owners;
    private readonly ChecklistTemplateTaskInputResolver _taskResolver;

    public ChecklistTemplatePackExecutor(
        IChecklistTemplateRepository checklistTemplates,
        ILegalEntityRepository legalEntities,
        ITenantOwnerLookup owners,
        ChecklistTemplateTaskInputResolver taskResolver)
    {
        _checklistTemplates = checklistTemplates;
        _legalEntities = legalEntities;
        _owners = owners;
        _taskResolver = taskResolver;
    }

    public string TemplateType => ConfigurationTemplate.TypeOnboarding;

    public async Task<IReadOnlyList<string>> ValidatePayloadAsync(string payloadJson, CancellationToken ct = default)
    {
        ChecklistTemplatePackPayloadV1 payload;
        try
        {
            payload = ChecklistTemplatePackPayloadV1.Parse(payloadJson);
        }
        catch (JsonException ex)
        {
            return [$"payload_json is not a valid onboarding payload: {ex.Message}"];
        }

        var errors = new List<string>();
        if (payload.SchemaVersion != ChecklistTemplatePackPayloadV1.CurrentSchemaVersion)
            errors.Add($"schema_version must be {ChecklistTemplatePackPayloadV1.CurrentSchemaVersion}.");
        if (payload.ChecklistTemplates is not { Count: > 0 })
        {
            errors.Add("checklist_templates must list at least one checklist template.");
            return errors;
        }

        var validator = new CreateChecklistTemplateCommandValidator();
        var seen = new HashSet<(string, string)>();
        for (var i = 0; i < payload.ChecklistTemplates.Count; i++)
        {
            var item = payload.ChecklistTemplates[i];
            var label = $"checklist_templates[{i}] ({item?.Name})";
            if (item is null)
            {
                errors.Add($"checklist_templates[{i}] is empty.");
                continue;
            }
            if (item.Tasks is not { Count: > 0 })
            {
                errors.Add($"{label}: needs at least one task.");
                continue;
            }
            if (item.Tasks.Any(t => t is null))
            {
                errors.Add($"{label}: a task is empty.");
                continue;
            }

            // Same rules as the checklist builder. The placeholder ids stand in for the company and
            // for the tenant owner, who is only known when the template is applied.
            var command = ToCommand(item, Guid.NewGuid(), ownerUserId: Guid.NewGuid());
            errors.AddRange(validator.Validate(command).Errors.Select(e => $"{label}: {e.ErrorMessage}"));
            var resolved = await _taskResolver.ResolveAsync(Guid.Empty, command.LegalEntityId, ToResolverInputs(command), ct);
            if (!resolved.IsSuccess)
                errors.Add($"{label}: {resolved.Error}");

            if (!string.IsNullOrWhiteSpace(item.Name) && !seen.Add((item.TemplateType, item.Name.Trim().ToLowerInvariant())))
                errors.Add($"{label}: the same name and type is listed twice.");
        }

        return errors;
    }

    public async Task<ConfigurationTemplateExecutionResult> ExecuteAsync(Guid tenantId, string payloadJson, CancellationToken ct)
    {
        var payload = ChecklistTemplatePackPayloadV1.Parse(payloadJson);
        var created = new List<string>();
        var warnings = new List<string>();

        var legalEntities = await _legalEntities.ListAccessibleAsync(
            tenantId, Guid.Empty, hasManagementAccess: true, includeInactive: false, ct);
        if (legalEntities.Count == 0)
        {
            warnings.Add("The tenant has no active company, so no checklist templates were created.");
            return new ConfigurationTemplateExecutionResult(created, warnings);
        }

        Guid? ownerUserId = null;
        var needsOwner = payload.ChecklistTemplates.Any(t => t.Tasks.Any(task => task.OwnerType != ChecklistTaskOwnerTypes.Employee));
        if (needsOwner)
        {
            ownerUserId = await _owners.GetOwnerUserIdAsync(tenantId, ct)
                ?? throw new ConfigurationTemplateExecutionException(
                    "The tenant has no owner user yet, and some checklist tasks must be assigned to a person. Invite the owner first, then apply again.");
        }

        foreach (var legalEntity in legalEntities)
        {
            foreach (var item in payload.ChecklistTemplates)
            {
                var name = item.Name.Trim();
                if (await _checklistTemplates.ExistsByNameAsync(tenantId, legalEntity.Id, item.TemplateType, name, ct))
                {
                    warnings.Add($"{Capitalize(item.TemplateType)} checklist \"{name}\" skipped for {legalEntity.Name}: a template with this name already exists.");
                    continue;
                }

                var command = ToCommand(item, legalEntity.Id, ownerUserId ?? Guid.Empty);
                var resolved = await _taskResolver.ResolveAsync(tenantId, legalEntity.Id, ToResolverInputs(command), ct);
                if (!resolved.IsSuccess)
                    throw new ConfigurationTemplateExecutionException($"Checklist \"{name}\" could not be created: {resolved.Error}");

                await _checklistTemplates.AddAsync(new ChecklistTemplate
                {
                    Id = SequentialGuid.NewId(),
                    TenantId = tenantId,
                    Name = name,
                    TemplateType = item.TemplateType,
                    LegalEntityId = legalEntity.Id,
                    TasksJson = ChecklistTaskJsonContract.SerializeTemplateTasks(resolved.Value!),
                    IsActive = true,
                }, ct);
                await _checklistTemplates.SaveChangesAsync(ct);

                created.Add($"{Capitalize(item.TemplateType)} checklist \"{name}\" for {legalEntity.Name}");
                var ownerTasks = item.Tasks.Count(t => t.OwnerType != ChecklistTaskOwnerTypes.Employee);
                if (ownerTasks > 0)
                    warnings.Add($"{Capitalize(item.TemplateType)} checklist \"{name}\" for {legalEntity.Name}: {ownerTasks} manager/HR/IT task(s) are assigned to the tenant owner. Reassign them in Checklist templates.");
            }
        }

        return new ConfigurationTemplateExecutionResult(created, warnings);
    }

    private static CreateChecklistTemplateCommand ToCommand(ChecklistTemplatePackItem item, Guid legalEntityId, Guid ownerUserId) => new(
        Name: item.Name,
        TemplateType: item.TemplateType,
        LegalEntityId: legalEntityId,
        DepartmentId: null,
        PositionId: null,
        Tasks: item.Tasks.Select(t => new CreateChecklistTemplateTaskInput(
            Title: t.Title,
            OwnerType: t.OwnerType,
            AssignedToId: t.OwnerType == ChecklistTaskOwnerTypes.Employee ? null : ownerUserId,
            AssigneePositionId: null,
            DueOffsetDays: t.DueOffsetDays,
            Sequence: t.Sequence,
            IsRequired: t.IsRequired,
            Category: t.Category,
            Description: t.Description,
            Priority: t.Priority)).ToList());

    private static IReadOnlyList<ChecklistTemplateTaskInput> ToResolverInputs(CreateChecklistTemplateCommand command) =>
        command.Tasks.Select(t => new ChecklistTemplateTaskInput(
            t.Title, t.OwnerType, t.AssignedToId, t.AssigneePositionId, t.DueOffsetDays, t.Sequence, t.IsRequired,
            t.IsBypassable, t.BypassPenaltyDescription, t.Category, t.Description, t.Priority, t.AttachmentFileIds)).ToList();

    private static string Capitalize(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
