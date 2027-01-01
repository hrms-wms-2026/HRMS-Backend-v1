using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Helpers;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.SharedPlatform;

public sealed class EfNotificationDeliveryRepository : INotificationDeliveryRepository
{
    private readonly ApplicationDbContext _db;

    public EfNotificationDeliveryRepository(ApplicationDbContext db) => _db = db;

    public async Task<bool> ExistsAsync(Guid tenantId, Guid eventId, Guid recipientUserId, NotificationChannels channel, CancellationToken ct = default)
    {
        // Pending in this unit of work (same event enqueued twice in one transaction) counts too; the unique
        // index ix_notification_deliveries_identity is the final guard against concurrent writers.
        if (_db.NotificationDeliveries.Local.Any(d => d.TenantId == tenantId && d.EventId == eventId
                && d.RecipientUserId == recipientUserId && d.Channel == channel))
            return true;

        return await _db.NotificationDeliveries.AnyAsync(d => d.TenantId == tenantId && d.EventId == eventId
            && d.RecipientUserId == recipientUserId && d.Channel == channel, ct);
    }

    public async Task AddAsync(NotificationDelivery delivery, CancellationToken ct = default)
        => await _db.NotificationDeliveries.AddAsync(delivery, ct);

    public Task<NotificationDelivery?> GetTrackedAsync(Guid deliveryId, CancellationToken ct = default)
        => _db.NotificationDeliveries.FirstOrDefaultAsync(d => d.Id == deliveryId, ct);

    public async Task<IReadOnlyList<NotificationDelivery>> ListPendingTrayAsync(
        Guid tenantId, Guid recipientUserId, DateTimeOffset now, int max, CancellationToken ct = default)
        => await _db.NotificationDeliveries.AsNoTracking()
            .Where(d => d.TenantId == tenantId && d.RecipientUserId == recipientUserId
                && d.Channel == NotificationChannels.Tray && d.Status == NotificationDeliveryStatus.Pending
                && d.ExpiresAt > now)
            .OrderBy(d => d.CreatedAt)
            .Take(max)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, bool>> ListRecentRecipientsAsync(
        Guid tenantId, string eventKey, Guid relatedEntityId, IReadOnlyCollection<Guid> recipientUserIds, DateTimeOffset since,
        CancellationToken ct = default)
    {
        // Channel and recipient first: the index on (tenant, channel, recipient, status) covers them.
        var channels = NotificationChannelNames.Each(NotificationEventCatalog.Get(eventKey).SupportedChannels).ToList();
        var saved = await _db.NotificationDeliveries.AsNoTracking()
            .Where(d => d.TenantId == tenantId && channels.Contains(d.Channel) && recipientUserIds.Contains(d.RecipientUserId)
                && d.EventKey == eventKey && d.RelatedEntityId == relatedEntityId && d.CreatedAt > since)
            .Select(d => new { d.RecipientUserId, d.Status })
            .Distinct()
            .ToListAsync(ct);
        var pending = _db.NotificationDeliveries.Local
            .Where(d => d.TenantId == tenantId && d.EventKey == eventKey && d.RelatedEntityId == relatedEntityId
                && d.CreatedAt > since && recipientUserIds.Contains(d.RecipientUserId))
            .Select(d => new { d.RecipientUserId, d.Status });
        return saved.Concat(pending)
            .GroupBy(d => d.RecipientUserId)
            .ToDictionary(g => g.Key, g => g.Any(d => d.Status != NotificationDeliveryStatus.Skipped));
    }

    /// <remarks>Cross-tenant by design: NotificationTrayExpiryJob runs it in admin mode, where both the EF tenant
    /// filter and the RLS policy pass every tenant's rows. No IgnoreQueryFilters needed.</remarks>
    public Task<int> ExpirePendingTrayAsync(DateTimeOffset now, CancellationToken ct = default)
        => _db.NotificationDeliveries
            .Where(d => d.Channel == NotificationChannels.Tray && d.Status == NotificationDeliveryStatus.Pending && d.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Status, NotificationDeliveryStatus.Expired)
                .SetProperty(d => d.StatusReason, "not_collected_before_expiry")
                .SetProperty(d => d.UpdatedAt, now)
                .SetProperty(d => d.CompletedAt, now), ct);
}
