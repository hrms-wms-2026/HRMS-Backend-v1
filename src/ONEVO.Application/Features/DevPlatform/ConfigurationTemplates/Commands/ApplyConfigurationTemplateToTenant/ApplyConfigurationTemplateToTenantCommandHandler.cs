using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Helpers;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Mappers;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.ConfigurationTemplates.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Commands.ApplyConfigurationTemplateToTenant;

public sealed class ApplyConfigurationTemplateToTenantCommandHandler
    : IRequestHandler<ApplyConfigurationTemplateToTenantCommand, Result<ApplyConfigurationTemplateResultDto>>
{
    private const string NoExecutorWarning =
        "Applying this template type does not change tenant data yet; only the audit application row was written.";

    private readonly ITenantRepository _tenants;
    private readonly IConfigurationTemplateRepository _templates;
    private readonly ITenantConfigurationTemplateApplicationRepository _applications;
    private readonly IModuleEntitlementService _entitlements;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ConfigurationTemplateExecutorResolver _executors;

    public ApplyConfigurationTemplateToTenantCommandHandler(
        ITenantRepository tenants,
        IConfigurationTemplateRepository templates,
        ITenantConfigurationTemplateApplicationRepository applications,
        IModuleEntitlementService entitlements,
        IUnitOfWork unitOfWork,
        ConfigurationTemplateExecutorResolver executors)
    {
        _tenants = tenants;
        _templates = templates;
        _applications = applications;
        _entitlements = entitlements;
        _unitOfWork = unitOfWork;
        _executors = executors;
    }

    public async Task<Result<ApplyConfigurationTemplateResultDto>> Handle(
        ApplyConfigurationTemplateToTenantCommand request,
        CancellationToken ct)
    {
        var tenant = await _tenants.GetByIdAsync(request.TenantId, ct);
        if (tenant is null)
        {
            return Result<ApplyConfigurationTemplateResultDto>.NotFound("Tenant not found.");
        }

        var template = await _templates.GetByIdAsync(request.TemplateId, ct);
        if (template is null)
        {
            return Result<ApplyConfigurationTemplateResultDto>.NotFound("Configuration template not found.");
        }

        if (!template.IsActive)
        {
            return Result<ApplyConfigurationTemplateResultDto>.Failure("This configuration template is not active.");
        }

        var requiredModuleKey = ConfigurationTemplateModuleRequirement.RequiredModuleKeyFor(template.TemplateType);
        if (requiredModuleKey is not null)
        {
            var isEntitled = await _entitlements.IsModuleEnabledAsync(request.TenantId, requiredModuleKey, ct);
            if (!isEntitled)
            {
                return Result<ApplyConfigurationTemplateResultDto>.Failure(
                    $"Module '{requiredModuleKey}' is not entitled for this tenant. Apply template is blocked.");
            }
        }

        var executor = _executors.For(template.TemplateType);
        if (executor is not null)
        {
            var payloadErrors = await executor.ValidatePayloadAsync(template.PayloadJson, ct);
            if (payloadErrors.Count > 0)
            {
                return Result<ApplyConfigurationTemplateResultDto>.Failure(
                    "The template payload is not valid: " + string.Join(" ", payloadErrors));
            }
        }

        // All-or-nothing: the tenant rows the executor creates and the audit row commit together.
        // Anything that already exists is skipped (never overwritten) and listed in warnings_json.
        try
        {
            var (application, warnings) = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                var warnings = new List<string>();
                if (executor is null)
                {
                    warnings.Add(NoExecutorWarning);
                }
                else
                {
                    var execution = await executor.ExecuteAsync(request.TenantId, template.PayloadJson, innerCt);
                    warnings.AddRange(execution.Warnings);
                    if (execution.Created.Count == 0)
                        warnings.Add("Nothing new was created: everything in this template already exists for the tenant.");
                }

                var application = new TenantConfigurationTemplateApplication
                {
                    Id = SequentialGuid.NewId(),
                    TenantId = request.TenantId,
                    ConfigurationTemplateId = template.Id,
                    TemplateType = template.TemplateType,
                    AppliedVersion = template.Version,
                    AppliedPayloadJson = template.PayloadJson,
                    CustomPayloadJson = null,
                    WarningsJson = ConfigurationTemplateMapper.SerializeStringList(warnings),
                    Status = TenantConfigurationTemplateApplication.StatusApplied,
                    AppliedById = request.AppliedById,
                    AppliedAt = DateTimeOffset.UtcNow
                };

                await _applications.AddAsync(application, innerCt);
                await _unitOfWork.SaveChangesAsync(innerCt);
                return (application, (IReadOnlyList<string>)warnings);
            }, ct);

            return Result<ApplyConfigurationTemplateResultDto>.Success(
                new ApplyConfigurationTemplateResultDto(application.Id, application.AppliedVersion, warnings));
        }
        catch (ConfigurationTemplateExecutionException ex)
        {
            _unitOfWork.ClearTracking();
            return Result<ApplyConfigurationTemplateResultDto>.Failure(ex.Message, 422);
        }
    }
}
