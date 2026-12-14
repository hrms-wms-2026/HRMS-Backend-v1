using MediatR;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.Monitoring.CheckIn.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.Screenshots.RepositoryInterfaces;
using ONEVO.Domain.Errors;
using ONEVO.Domain.Features.Monitoring.Screenshots.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Monitoring.Screenshots.Commands.CompleteAgentCommand;

public class CompleteAgentCommandHandler : IRequestHandler<CompleteAgentCommandCommand, Result>
{
    private readonly IAgentCommandRepository _commands;
    private readonly IEvidenceAssetRepository _assets;
    private readonly ITrayCurrentDevice _device;
    private readonly ITenantRepository _tenants;
    private readonly ITenantContextSwitcher _tenantSwitcher;
    private readonly ITrayEmployeeIdentityResolver _employeeIdentity;
    private readonly IDateTimeProvider _clock;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<CompleteAgentCommandHandler> _logger;

    public CompleteAgentCommandHandler(
        IAgentCommandRepository commands,
        IEvidenceAssetRepository assets,
        ITrayCurrentDevice device,
        ITenantRepository tenants,
        ITenantContextSwitcher tenantSwitcher,
        ITrayEmployeeIdentityResolver employeeIdentity,
        IDateTimeProvider clock,
        IUnitOfWork unitOfWork,
        ILogger<CompleteAgentCommandHandler> logger)
    {
        _commands = commands;
        _assets = assets;
        _device = device;
        _tenants = tenants;
        _tenantSwitcher = tenantSwitcher;
        _employeeIdentity = employeeIdentity;
        _clock = clock;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<Result> Handle(CompleteAgentCommandCommand request, CancellationToken cancellationToken)
    {
        if (!_device.IsAuthenticated
            || _device.TenantId == Guid.Empty
            || _device.UserId == Guid.Empty
            || _device.DeviceRegistrationId == Guid.Empty)
        {
            return Result.Failure("A valid tray device token is required.", 401);
        }

        var tenant = await _tenants.GetByIdAsync(_device.TenantId, cancellationToken);
        if (tenant is null)
            return Result.Failure("Tenant not found.", 401);

        // Tray requests hit the base host (system mode) — see IngestActivitySnapshotsCommandHandler.
        await _tenantSwitcher.SwitchToTenantAsync(
            new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, PlanCode: null),
            cancellationToken);

        var tenantId = _device.TenantId;
        var deviceId = _device.DeviceRegistrationId;

        var command = await _commands.GetByIdAsync(tenantId, request.CommandId, cancellationToken);

        if (command is null)
            return Result.Failure(MonitoringErrors.AgentCommandNotFound, 404);

        if (command.AgentDeviceId != deviceId)
            return Result.Failure(MonitoringErrors.AgentCommandDeviceMismatch, 403);

        // Natural idempotency: already completed → agent can safely retry on network failure
        if (command.Status == "completed")
        {
            _logger.LogInformation(
                "CompleteAgentCommand replayed for already-completed command. CommandId={CommandId}",
                request.CommandId);
            return Result.Success();
        }

        if (command.Status is AgentCommandStatuses.Failed or AgentCommandStatuses.Expired)
            return Result.Failure(MonitoringErrors.AgentCommandAlreadySettled, 409);

        var now = _clock.UtcNow;

        if (command.ExpiresAt <= now)
            return Result.Failure(MonitoringErrors.AgentCommandExpired, 410);

        if (request.Success && request.FileRecordId.HasValue)
        {
            // Resolves the real CoreHR Employee.Id to store, falling back to the raw UserId when
            // no Employee row exists yet - see ITrayEmployeeIdentityResolver's own doc comment.
            var employeeId = await _employeeIdentity.ResolveEmployeeIdAsync(
                tenantId, _device.UserId, _device.LegalEntityId, cancellationToken);

            var asset = new MonitoringEvidenceAsset
            {
                Id = SequentialGuid.NewId(),
                TenantId = tenantId,
                EmployeeId = employeeId,
                AgentDeviceId = deviceId,
                AgentCommandId = request.CommandId,
                FileRecordId = request.FileRecordId.Value,
                EvidenceType = MonitoringEvidenceTypes.Screenshot,
                Source = "agent",
                TriggerType = MonitoringEvidenceTriggers.OnDemand,
                CapturedAt = request.CapturedAt,
                CreatedAt = now
            };

            _assets.Add(asset);
            command.Status = AgentCommandStatuses.Completed;
            command.CompletedAt = now;
            command.ResultJson = request.ResultJson;
        }
        else
        {
            command.Status = AgentCommandStatuses.Failed;
            command.CompletedAt = now;
            command.ResultJson = request.ResultJson;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Agent command completed. CommandId={CommandId} Success={Success}",
            request.CommandId, request.Success);

        return Result.Success();
    }
}
