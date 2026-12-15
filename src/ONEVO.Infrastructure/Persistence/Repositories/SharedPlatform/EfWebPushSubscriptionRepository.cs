using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.SharedPlatform;

public sealed class EfWebPushSubscriptionRepository(ApplicationDbContext db) : IWebPushSubscriptionRepository
{
    public Task<bool> ExistsForUserAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
        => db.WebPushSubscriptions.AnyAsync(s => s.TenantId == tenantId && s.UserId == userId, ct);

    public async Task<IReadOnlyList<WebPushSubscription>> ListTrackedAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
        => await db.WebPushSubscriptions.Where(s => s.TenantId == tenantId && s.UserId == userId)
            .OrderByDescending(s => s.ConfirmedAt)
            .ToListAsync(ct);

    // SQL Server compares text without regard to case, but an endpoint is case sensitive.
    public async Task<WebPushSubscription?> GetTrackedByEndpointAsync(Guid tenantId, string endpoint, CancellationToken ct = default)
        => (await db.WebPushSubscriptions.Where(s => s.TenantId == tenantId && s.Endpoint == endpoint).ToListAsync(ct))
            .FirstOrDefault(s => string.Equals(s.Endpoint, endpoint, StringComparison.Ordinal));

    public async Task AddAsync(WebPushSubscription subscription, CancellationToken ct = default)
        => await db.WebPushSubscriptions.AddAsync(subscription, ct);

    public void Remove(WebPushSubscription subscription) => db.WebPushSubscriptions.Remove(subscription);
}
