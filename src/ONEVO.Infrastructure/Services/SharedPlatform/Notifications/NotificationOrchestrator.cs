using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.Helpers;
using ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;
using ONEVO.Application.Features.SharedPlatform.Notifications.Rendering;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Notifications;

/// <inheritdoc cref="INotificationOrchestrator"/>
public sealed class NotificationOrchestrator : INotificationOrchestrator
{
    /// <summary>A popup not shown within this window is marked Expired rather than shown late.</summary>
    public static readonly TimeSpan PopupExpiry = TimeSpan.FromHours(24);

    private const NotificationChannels PopupChannels = NotificationChannels.Tray | NotificationChannels.WebPush;

    // Why a popup channel was skipped: where the alert went instead (DEC-251), or why nothing can show it.
    public const string WebAppOpenReason = "web_app_open";
    public const string TrayOnlineReason = "tray_online";
    public const string SentByWebPushReason = "sent_by_web_push";
    public const string NoSubscribedBrowserReason = "no_subscribed_browser";
    public const string PopupsOffReason = "popups_off";

    private readonly ITenantNotificationRuleRepository _rules;
    private readonly INotificationTemplateStore _templates;
    private readonly INotificationDeliveryRepository _deliveries;
    private readonly INotificationTemplateRenderer _renderer;
    private readonly IOutboxWriter _outbox;
    private readonly IDateTimeProvider _clock;
    private readonly ILogger<NotificationOrchestrator> _logger;
    private readonly INotificationRepository _inbox;
    private readonly IWebAppConnectionPresence? _webApp;
    private readonly ITrayConnectionPresence? _trays;
    private readonly IWebPushReach? _webPush;
    private readonly IUserNotificationPreferenceRepository? _preferences;

    public NotificationOrchestrator(
        ITenantNotificationRuleRepository rules, INotificationTemplateStore templates,
        INotificationDeliveryRepository deliveries, INotificationTemplateRenderer renderer,
        IOutboxWriter outbox, IDateTimeProvider clock, ILogger<NotificationOrchestrator> logger,
        INotificationRepository inbox, IWebAppConnectionPresence? webApp = null,
        ITrayConnectionPresence? trays = null, IWebPushReach? webPush = null,
        IUserNotificationPreferenceRepository? preferences = null)
    {
        _preferences = preferences;
        _webApp = webApp;
        _trays = trays;
        _webPush = webPush;
        _inbox = inbox;
        _rules = rules;
        _templates = templates;
        _deliveries = deliveries;
        _renderer = renderer;
        _outbox = outbox;
        _clock = clock;
        _logger = logger;
    }

    public async Task EnqueueAsync(NotificationDispatchRequest request, CancellationToken ct = default)
    {
        var definition = NotificationEventCatalog.Get(request.EventKey);
        var rule = EffectiveNotificationRule.Resolve(definition, await _rules.GetAsync(request.TenantId, request.EventKey, ct));
        if (rule.Channels == NotificationChannels.None)
            return;

        var (template, version, failure) = await ResolveVersionAsync(definition, rule.TemplateId, ct);
        RenderedNotificationContent? content = null;
        if (version is not null)
        {
            var rendered = _renderer.Render(version.ToContent(), definition, request.Variables);
            if (rendered.IsSuccess)
                content = rendered.Content;
            else
                failure = "render_failed";
        }
        if (failure is not null)
        {
            // Variable names only - values may carry personal data.
            _logger.LogError(
                "Notification {EventKey} event {EventId} for tenant {TenantId} could not be prepared: {Reason}.",
                request.EventKey, request.EventId, request.TenantId, failure);
        }

        var now = _clock.UtcNow;
        var channels = _webPush is { IsEnabled: true } ? rule.Channels : rule.Channels & ~NotificationChannels.WebPush;
        // Decided here rather than when a popup is sent, because the tray collects pending deliveries on its own as well.
        var (popupChannel, popupReason) = content is null || (channels & PopupChannels) == NotificationChannels.None
            ? default
            : await ChoosePopupAsync(
                request, channels,
                webAppAlerts: definition.WebAppAlertsItself || (channels.HasFlag(NotificationChannels.InApp) && template is { InAppEnabled: true }), ct);
        Guid? inboxRowId = null; // InApp comes before the popups in NotificationChannelNames.Each
        foreach (var channel in NotificationChannelNames.Each(channels))
        {
            if (await _deliveries.ExistsAsync(request.TenantId, request.EventId, request.RecipientUserId, channel, ct))
                continue;

            var delivery = new NotificationDelivery
            {
                Id = Guid.NewGuid(), TenantId = request.TenantId, EventId = request.EventId, EventKey = request.EventKey,
                RecipientUserId = request.RecipientUserId, Channel = channel, TemplateVersionId = version?.Id,
                RelatedEntityType = request.RelatedEntityType, RelatedEntityId = request.RelatedEntityId,
                ActionKey = content?.ActionKey ?? NotificationActionKeys.None, CreatedAt = now,
                ExpiresAt = PopupChannels.HasFlag(channel) ? now.Add(definition.PopupLifetime ?? PopupExpiry) : null
            };

            if (content is null)
            {
                delivery.Title = definition.DisplayName;
                delivery.Status = NotificationDeliveryStatus.Failed;
                delivery.StatusReason = failure;
                delivery.CompletedAt = now;
                await _deliveries.AddAsync(delivery, ct);
                continue;
            }

            (delivery.Title, delivery.Body) = PopupChannels.HasFlag(channel)
                ? (content.TrayTitle, content.TrayBody)
                : (content.InAppTitle, content.InAppBody);
            if (channel == NotificationChannels.Email)
            {
                delivery.EmailSubject = content.EmailSubject;
                delivery.EmailHtml = content.EmailHtml;
                delivery.EmailText = content.EmailText;
            }

            if (channel == NotificationChannels.InApp)
            {
                // A database write, not an external side effect: written in the producer's own transaction, exactly
                // when the legacy dispatcher wrote it, so it is never late and never ahead of an inbox refresh.
                if (template is { InAppEnabled: false })
                {
                    delivery.Status = NotificationDeliveryStatus.Skipped;
                    delivery.StatusReason = "in_app_disabled";
                    delivery.CompletedAt = now;
                }
                else
                {
                    var row = new Notification
                    {
                        Id = Guid.NewGuid(), TenantId = request.TenantId, RecipientUserId = request.RecipientUserId,
                        TemplateCode = request.EventKey, Title = delivery.Title, Body = delivery.Body,
                        RelatedEntityType = request.RelatedEntityType, RelatedEntityId = request.RelatedEntityId,
                        IsRead = false, CreatedAt = now
                    };
                    await _inbox.AddAsync(row, ct);
                    await _outbox.EnqueueNotificationRealtimeAsync(row, ct);
                    delivery.NotificationId = row.Id;
                    delivery.Status = NotificationDeliveryStatus.AvailableInInbox;
                    delivery.AttemptCount = 1;
                    delivery.CompletedAt = now;
                    inboxRowId = row.Id;
                }
                await _deliveries.AddAsync(delivery, ct);
                continue;
            }

            if (PopupChannels.HasFlag(channel) && channel != popupChannel)
            {
                delivery.Status = NotificationDeliveryStatus.Skipped;
                delivery.StatusReason = popupReason;
                delivery.CompletedAt = now;
                await _deliveries.AddAsync(delivery, ct);
                continue;
            }

            if (channel == NotificationChannels.WebPush)
                delivery.NotificationId = inboxRowId;
            await _deliveries.AddAsync(delivery, ct);
            // Email and Web Push are delivered through the outbox. The tray collects its own pending deliveries;
            // it only gets a post-commit wake-up so it fetches now rather than on its slow fallback poll.
            if (channel == NotificationChannels.Tray)
                await _outbox.EnqueueAsync(OutboxMessageTypes.NotificationTrayPush,
                    new NotificationTrayPushPayload(delivery.TenantId, delivery.RecipientUserId), delivery.TenantId, ct);
            else
                await _outbox.EnqueueAsync(OutboxMessageTypes.NotificationDelivery,
                    new NotificationDeliveryPayload(delivery.Id, delivery.TenantId), delivery.TenantId, ct);
        }
    }

    /// <summary>
    /// One place alerts, never two (DEC-251): the open web app, else the tray, else Web Push. Returns the popup channel to
    /// use (None when the web app alerts) and why the other one is skipped. With nowhere to show it now, the alert waits
    /// for the tray. A user who turned desktop popups off gets none, on the tray either.
    /// </summary>
    private async Task<(NotificationChannels Channel, string Reason)> ChoosePopupAsync(
        NotificationDispatchRequest request, NotificationChannels channels, bool webAppAlerts, CancellationToken ct)
    {
        var (tenantId, userId) = (request.TenantId, request.RecipientUserId);
        if (webAppAlerts && _webApp?.IsConnected(tenantId, userId) == true)
            return (NotificationChannels.None, WebAppOpenReason);

        if (_preferences is not null && await _preferences.GetAsync(tenantId, userId, ct) is { DesktopEnabled: false })
            return (NotificationChannels.None, PopupsOffReason);

        var trayAllowed = channels.HasFlag(NotificationChannels.Tray);
        if (trayAllowed && _trays?.IsConnected(tenantId, userId) == true)
            return (NotificationChannels.Tray, TrayOnlineReason);

        if (channels.HasFlag(NotificationChannels.WebPush) && _webPush is not null && await _webPush.CanReachAsync(tenantId, userId, ct))
            return (NotificationChannels.WebPush, SentByWebPushReason);

        return (trayAllowed ? NotificationChannels.Tray : NotificationChannels.None, NoSubscribedBrowserReason);
    }

    private async Task<(NotificationTemplate? Template, NotificationTemplateVersion? Version, string? Failure)> ResolveVersionAsync(
        NotificationEventDefinition definition, Guid? selectedTemplateId, CancellationToken ct)
    {
        NotificationTemplate? template = null;
        if (selectedTemplateId is { } templateId)
        {
            var selected = await _templates.GetTrackedAsync(templateId, ct);
            if (selected is not null && selected.EventKey == definition.Key && selected.ActiveVersionId is not null)
                template = selected;
        }
        // A selected template that was since unpublished or removed falls back to the product default.
        template ??= await _templates.GetDefaultForEventAsync(definition.Key, ct);
        if (template?.ActiveVersionId is not { } versionId)
            return (template, null, "no_published_template");

        var version = await _templates.GetVersionAsync(versionId, ct);
        return version is null ? (template, null, "no_published_template") : (template, version, null);
    }
}
