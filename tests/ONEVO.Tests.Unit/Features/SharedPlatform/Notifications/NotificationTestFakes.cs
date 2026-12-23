using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;

/// <summary>List-backed stand-ins for the notification repositories, shared by the notification tests.</summary>
internal static class NotificationTestFakes
{
    internal sealed class FakeDeliveryRepository : INotificationDeliveryRepository
    {
        public List<NotificationDelivery> Deliveries { get; } = [];

        public Task<bool> ExistsAsync(Guid tenantId, Guid eventId, Guid recipientUserId, NotificationChannels channel, CancellationToken ct = default)
            => Task.FromResult(Deliveries.Any(d => d.TenantId == tenantId && d.EventId == eventId && d.RecipientUserId == recipientUserId && d.Channel == channel));
        public Task AddAsync(NotificationDelivery delivery, CancellationToken ct = default) { Deliveries.Add(delivery); return Task.CompletedTask; }
        public Task<NotificationDelivery?> GetTrackedAsync(Guid deliveryId, CancellationToken ct = default)
            => Task.FromResult(Deliveries.FirstOrDefault(d => d.Id == deliveryId));
        public Task<IReadOnlyList<NotificationDelivery>> ListPendingTrayAsync(Guid tenantId, Guid recipientUserId, DateTimeOffset now, int max, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<NotificationDelivery>>(Deliveries
                .Where(d => d.TenantId == tenantId && d.RecipientUserId == recipientUserId && d.Channel == NotificationChannels.Tray
                    && d.Status == NotificationDeliveryStatus.Pending && d.ExpiresAt > now)
                .OrderBy(d => d.CreatedAt).Take(max).ToList());
        public Task<IReadOnlyDictionary<Guid, bool>> ListRecentRecipientsAsync(
            Guid tenantId, string eventKey, Guid relatedEntityId, IReadOnlyCollection<Guid> recipientUserIds, DateTimeOffset since, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, bool>>(Deliveries
                .Where(d => d.TenantId == tenantId && d.EventKey == eventKey && d.RelatedEntityId == relatedEntityId
                    && recipientUserIds.Contains(d.RecipientUserId) && d.CreatedAt > since)
                .GroupBy(d => d.RecipientUserId).ToDictionary(g => g.Key, g => g.Any(d => d.Status != NotificationDeliveryStatus.Skipped)));
        public Task<int> ExpirePendingTrayAsync(DateTimeOffset now, CancellationToken ct = default)
        {
            var expired = Deliveries.Where(d => d.Channel == NotificationChannels.Tray && d.Status == NotificationDeliveryStatus.Pending && d.ExpiresAt <= now).ToList();
            expired.ForEach(d => { d.Status = NotificationDeliveryStatus.Expired; d.StatusReason = "not_collected_before_expiry"; d.CompletedAt = now; });
            return Task.FromResult(expired.Count);
        }
    }

    internal sealed class FakeTemplateStore : INotificationTemplateStore
    {
        public List<NotificationTemplate> Templates { get; } = [];
        public List<NotificationTemplateVersion> Versions { get; } = [];

        public Task<IReadOnlyList<NotificationTemplate>> ListAsync(string? eventKey, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<NotificationTemplate>>(Templates.Where(t => eventKey == null || t.EventKey == eventKey).ToList());
        public Task<NotificationTemplate?> GetTrackedAsync(Guid templateId, CancellationToken ct = default)
            => Task.FromResult(Templates.FirstOrDefault(t => t.Id == templateId));
        public Task<bool> CodeExistsAsync(string code, CancellationToken ct = default) => Task.FromResult(Templates.Any(t => t.Code == code));
        public Task<NotificationTemplate?> GetDefaultForEventAsync(string eventKey, CancellationToken ct = default)
            => Task.FromResult(Templates.FirstOrDefault(t => t.Code == eventKey));
        public Task<IReadOnlyList<NotificationTemplateVersion>> ListVersionsAsync(Guid templateId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<NotificationTemplateVersion>>(Versions.Where(v => v.TemplateId == templateId).ToList());
        public Task<NotificationTemplateVersion?> GetVersionAsync(Guid versionId, CancellationToken ct = default)
            => Task.FromResult(Versions.FirstOrDefault(v => v.Id == versionId));
        public Task<NotificationTemplateVersion?> GetTrackedDraftAsync(Guid templateId, CancellationToken ct = default)
            => Task.FromResult(Versions.FirstOrDefault(v => v.TemplateId == templateId && v.Status == NotificationTemplateVersionStatus.Draft));
        public Task<int> GetLatestVersionNumberAsync(Guid templateId, CancellationToken ct = default)
            => Task.FromResult(Versions.Where(v => v.TemplateId == templateId).Select(v => v.Version).DefaultIfEmpty(0).Max());
        public Task AddTemplateAsync(NotificationTemplate template, CancellationToken ct = default) { Templates.Add(template); return Task.CompletedTask; }
        public Task AddVersionAsync(NotificationTemplateVersion version, CancellationToken ct = default) { Versions.Add(version); return Task.CompletedTask; }
    }

    internal sealed class FakeRuleRepository : ITenantNotificationRuleRepository
    {
        public List<TenantNotificationRule> Rules { get; } = [];

        public Task<IReadOnlyList<TenantNotificationRule>> ListAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<TenantNotificationRule>>(Rules.Where(r => r.TenantId == tenantId).ToList());
        public Task<TenantNotificationRule?> GetTrackedAsync(Guid tenantId, string eventKey, CancellationToken ct = default)
            => Task.FromResult(Rules.FirstOrDefault(r => r.TenantId == tenantId && r.EventKey == eventKey));
        public Task<TenantNotificationRule?> GetAsync(Guid tenantId, string eventKey, CancellationToken ct = default)
            => GetTrackedAsync(tenantId, eventKey, ct);
        public Task AddAsync(TenantNotificationRule rule, CancellationToken ct = default) { Rules.Add(rule); return Task.CompletedTask; }
        public void Remove(TenantNotificationRule rule) => Rules.Remove(rule);
    }

    internal sealed class FakeCache : ICacheService
    {
        private readonly Dictionary<string, object?> _items = [];
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
            => Task.FromResult(_items.TryGetValue(key, out var v) ? (T?)v : default);
        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default) { _items[key] = value; return Task.CompletedTask; }
        public Task RemoveAsync(string key, CancellationToken ct = default) { _items.Remove(key); return Task.CompletedTask; }
        public Task RemoveByPrefixAsync(string prefix, CancellationToken ct = default) => Task.CompletedTask;
    }
}
