using ONEVO.Application.Features.Monitoring.DeviceState.Commands.IngestDeviceStateSnapshots;
using ONEVO.Domain.Features.Monitoring.DeviceState.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Monitoring.DeviceState.Mappers;

public static class DeviceStateSnapshotMapper
{
    public static DeviceStateSnapshot ToEntity(
        DeviceStateSnapshotItem item,
        Guid tenantId,
        Guid employeeId,
        Guid agentDeviceId,
        DateTimeOffset createdAt)
    {
        return new DeviceStateSnapshot
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            EmployeeId = employeeId,
            AgentDeviceId = agentDeviceId,
            CapturedAt = item.CapturedAt,
            IdleSeconds = item.IdleSeconds,
            IsIdle = item.IsIdle, // Trusted verbatim from the agent for Phase 1 — server does not recompute from IdleSeconds
            Latitude = item.Latitude,
            Longitude = item.Longitude,
            AccuracyMeters = item.AccuracyMeters,
            CreatedAt = createdAt
        };
    }
}
