namespace ONEVO.Application.Common.ServiceInterfaces;

/// <summary>Finds a tenant's owner user: the earliest current holder of the built-in Owner role.</summary>
public interface ITenantOwnerLookup
{
    Task<Guid?> GetOwnerUserIdAsync(Guid tenantId, CancellationToken ct = default);
}
