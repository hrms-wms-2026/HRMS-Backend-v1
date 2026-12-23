using System.Text.Json;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Mappers;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Commands.CreateConfigurationTemplate;

public sealed class CreateConfigurationTemplateCommandHandler
    : IRequestHandler<CreateConfigurationTemplateCommand, Result<ConfigurationTemplateDto>>
{
    private readonly IConfigurationTemplateRepository _templates;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ConfigurationTemplateExecutorResolver? _executors;

    public CreateConfigurationTemplateCommandHandler(
        IConfigurationTemplateRepository templates,
        IUnitOfWork unitOfWork,
        ConfigurationTemplateExecutorResolver? executors = null)
    {
        _templates = templates;
        _unitOfWork = unitOfWork;
        _executors = executors;
    }

    public async Task<Result<ConfigurationTemplateDto>> Handle(
        CreateConfigurationTemplateCommand request,
        CancellationToken ct)
    {
        var templateKey = request.TemplateKey.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(templateKey) || templateKey.Length > 100)
        {
            return Result<ConfigurationTemplateDto>.Failure("template_key is required and must be at most 100 characters.");
        }

        if (!ConfigurationTemplate.AllTypes.Contains(request.TemplateType))
        {
            return Result<ConfigurationTemplateDto>.Failure(
                $"template_type must be one of: {string.Join(", ", ConfigurationTemplate.AllTypes)}.");
        }

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 150)
        {
            return Result<ConfigurationTemplateDto>.Failure("name is required and must be at most 150 characters.");
        }

        if (request.Description is { Length: > 500 })
        {
            return Result<ConfigurationTemplateDto>.Failure("description must be at most 500 characters.");
        }

        if (request.PayloadJson.ValueKind != JsonValueKind.Object)
        {
            return Result<ConfigurationTemplateDto>.Failure("payload_json must be a JSON object.");
        }

        // Typed payloads (time_off_policy, onboarding) are checked with the same validators the
        // tenant screens use, so a template can never hold a rule the app would reject.
        var payloadErrors = _executors is null ? [] : await _executors.ValidateAsync(request.TemplateType, request.PayloadJson.GetRawText(), ct);
        if (payloadErrors.Count > 0)
        {
            return Result<ConfigurationTemplateDto>.Failure("payload_json is not valid: " + string.Join(" ", payloadErrors));
        }

        if (await _templates.GetByTemplateKeyAsync(templateKey, ct) is not null)
        {
            return Result<ConfigurationTemplateDto>.Conflict($"template_key '{templateKey}' is already in use.");
        }

        var moduleKeys = request.ModuleKeys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Select(k => k.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var template = new ConfigurationTemplate
        {
            Id = SequentialGuid.NewId(),
            TemplateKey = templateKey,
            TemplateType = request.TemplateType,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Version = 1,
            ModuleKeysJson = ConfigurationTemplateMapper.SerializeStringList(moduleKeys),
            IndustryProfileTag = string.IsNullOrWhiteSpace(request.IndustryProfileTag) ? null : request.IndustryProfileTag.Trim(),
            PayloadJson = request.PayloadJson.GetRawText(),
            // IsSystem is never taken from client input: templates created through this
            // admin API are always editable custom templates. System (platform-curated,
            // immutable-via-update) templates are seeded separately and are not
            // creatable through this endpoint, regardless of what the caller requests.
            IsSystem = false,
            IsActive = true,
            CreatedById = request.CreatedById,
            CreatedAt = DateTimeOffset.UtcNow
        };

        await _templates.AddAsync(template, ct);
        await _unitOfWork.SaveChangesAsync(ct);

        return Result<ConfigurationTemplateDto>.Success(ConfigurationTemplateMapper.ToDto(template));
    }
}
