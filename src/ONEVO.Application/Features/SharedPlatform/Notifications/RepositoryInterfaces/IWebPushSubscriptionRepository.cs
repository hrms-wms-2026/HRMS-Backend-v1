using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;

/// <summary>Every call is scoped by an explicit tenant id in addition to the EF tenant filter and RLS.</summary>
public interface IWebPushSubscriptionRepository
{
    Task<bool> ExistsForUserAsync(Guid tenantId, Guid userId, CancellationToken ct = default);
    /// <summary>The user's browsers, most recently confirmed first.</summary>
    Task<IReadOnlyList<WebPushSubscription>> ListTrackedAsync(Guid tenantId, Guid userId, CancellationToken ct = default);
    Task<WebPushSubscription?> GetTrackedByEndpointAsync(Guid tenantId, string endpoint, CancellationToken ct = default);
    Task AddAsync(WebPushSubscription subscription, CancellationToken ct = default);
    void Remove(WebPushSubscription subscription);
}
