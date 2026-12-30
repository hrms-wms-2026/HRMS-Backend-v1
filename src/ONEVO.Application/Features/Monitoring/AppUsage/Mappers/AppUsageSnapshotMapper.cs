using ONEVO.Application.Features.Monitoring.AppUsage.Commands.IngestAppUsageSnapshots;
using ONEVO.Domain.Features.Monitoring.AppUsage.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Monitoring.AppUsage.Mappers;

public static class AppUsageSnapshotMapper
{
    public static AppUsageSnapshot ToEntity(
        AppUsageSnapshotItem item,
        Guid tenantId,
        Guid employeeId,
        Guid agentDeviceId,
        DateTimeOffset createdAt)
    {
        return new AppUsageSnapshot
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            EmployeeId = employeeId,
            AgentDeviceId = agentDeviceId,
            CapturedAt = item.CapturedAt,
            ProcessName = item.ProcessName,
            WindowTitleHash = item.WindowTitleHash,
            CreatedAt = createdAt
        };
    }
}
