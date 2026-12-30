using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Common.RepositoryInterfaces;

public interface INotificationRepository
{
    Task AddAsync(Notification notification, CancellationToken ct = default);
    Task<IReadOnlyList<Notification>> GetByRecipientAsync(Guid tenantId, Guid recipientUserId, bool unreadOnly, int page, int pageSize, CancellationToken ct = default);
    Task<int> GetUnreadCountAsync(Guid tenantId, Guid recipientUserId, CancellationToken ct = default);
    Task<Notification?> GetTrackedByIdForRecipientAsync(Guid tenantId, Guid id, Guid recipientUserId, CancellationToken ct = default);
    /// <summary>These recipients' notifications of the given templates about one item, read or not.</summary>
    Task<IReadOnlyList<Notification>> ListTrackedForItemAsync(
        Guid tenantId, IReadOnlyCollection<Guid> recipientUserIds, IReadOnlyCollection<string> templateCodes, string relatedEntityType,
        Guid relatedEntityId, CancellationToken ct = default);
    Task MarkAllReadAsync(Guid tenantId, Guid recipientUserId, CancellationToken ct = default);
    Task<NotificationTemplate?> GetTemplateByCodeAsync(string code, CancellationToken ct = default);
    Task AddTemplateRangeAsync(IReadOnlyList<NotificationTemplate> templates, CancellationToken ct = default);
    Task<bool> AnyTemplatesExistAsync(CancellationToken ct = default);
}
