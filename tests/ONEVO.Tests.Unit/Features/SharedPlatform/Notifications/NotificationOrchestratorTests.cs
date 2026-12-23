using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Infrastructure.Services.SharedPlatform.Notifications;
using Xunit;

namespace ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;

public class NotificationOrchestratorTests
{
    private const string Event = NotificationEventCatalog.FirstSliceEventKey;
    private static readonly DateTimeOffset Now = new(2026, 10, 18, 11, 0, 0, TimeSpan.Zero);

    private readonly NotificationTestFakes.FakeTemplateStore _store = new();
    private readonly NotificationTestFakes.FakeRuleRepository _rules = new();
    private readonly NotificationTestFakes.FakeDeliveryRepository _deliveries = new();
    private readonly Mock<IOutboxWriter> _outbox = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Mock<INotificationRepository> _inbox = new();
    private readonly List<Notification> _inboxRows = [];
    private readonly List<NotificationDeliveryPayload> _enqueued = [];
    private readonly List<NotificationTrayPushPayload> _trayPushes = [];
    private readonly List<NotificationWebRealtimePayload> _webPushes = [];
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _recipient = Guid.NewGuid();
    private readonly NotificationTemplate _template;

    public NotificationOrchestratorTests()
    {
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _inbox.Setup(i => i.AddAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Callback<Notification, CancellationToken>((n, _) => _inboxRows.Add(n)).Returns(Task.CompletedTask);
        _outbox.Setup(o => o.EnqueueAsync(OutboxMessageTypes.NotificationDelivery, It.IsAny<NotificationDeliveryPayload>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback<string, NotificationDeliveryPayload, Guid?, CancellationToken>((_, p, _, _) => _enqueued.Add(p))
            .Returns(Task.CompletedTask);
        _outbox.Setup(o => o.EnqueueAsync(OutboxMessageTypes.NotificationTrayPush, It.IsAny<NotificationTrayPushPayload>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback<string, NotificationTrayPushPayload, Guid?, CancellationToken>((_, p, _, _) => _trayPushes.Add(p))
            .Returns(Task.CompletedTask);
        _outbox.Setup(o => o.EnqueueAsync(OutboxMessageTypes.NotificationWebRealtime, It.IsAny<NotificationWebRealtimePayload>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback<string, NotificationWebRealtimePayload, Guid?, CancellationToken>((_, p, _, _) => _webPushes.Add(p))
            .Returns(Task.CompletedTask);
        _template = Publish(new NotificationTemplate { Id = Guid.NewGuid(), Code = Event, EventKey = Event, Name = "Default" },
            "Approval needed", "{{actorName}} asked about \"{{targetTitle}}\"");
    }

    private NotificationTemplate Publish(NotificationTemplate template, string title, string body)
    {
        var version = NotificationTemplateVersion.CreateDraft(template.Id, _store.Versions.Count(v => v.TemplateId == template.Id) + 1,
            new NotificationTemplateContent(title, body, null, null, null, null, null, null, NotificationActionKeys.OpenRelated), null, Now);
        version.Publish(null, Now);
        template.Activate(version, Now);
        if (!_store.Templates.Contains(template))
            _store.Templates.Add(template);
        _store.Versions.Add(version);
        return template;
    }

    private readonly Mock<IWebAppConnectionPresence> _webApp = new();
    private readonly Mock<ITrayConnectionPresence> _trays = new();
    private readonly Mock<IWebPushReach> _webPush = new();
    private readonly Mock<IUserNotificationPreferenceRepository> _preferences = new();

    private NotificationOrchestrator Build() => new(
        _rules, _store, _deliveries, new NotificationTemplateRenderer(), _outbox.Object, _clock.Object,
        NullLogger<NotificationOrchestrator>.Instance, _inbox.Object, _webApp.Object, _trays.Object, _webPush.Object, _preferences.Object);

    private NotificationDispatchRequest Request(Guid? eventId = null) => new(
        eventId ?? Guid.NewGuid(), Event, _tenant, _recipient,
        new Dictionary<string, string> { ["actorName"] = "Bala", ["actionLabel"] = "edited", ["targetTitle"] = "Q4 plan", ["decision"] = "" },
        "work_approval_request", Guid.NewGuid());

    private void Route(NotificationChannels channels, Guid? templateId = null)
        => _rules.Rules.Add(new TenantNotificationRule { Id = Guid.NewGuid(), TenantId = _tenant, EventKey = Event, EnabledChannels = channels, TemplateId = templateId });

    [Fact]
    public async Task Defaults_WriteTheInboxRowInTheCallersTransaction()
    {
        var request = Request();

        await Build().EnqueueAsync(request);

        // In-app is a database write, not an external side effect: it lands at the producer's commit, as before,
        // so the bell never refreshes ahead of the row.
        var row = _inboxRows.Should().ContainSingle().Subject;
        row.TemplateCode.Should().Be(Event);
        row.RecipientUserId.Should().Be(_recipient);
        row.RelatedEntityType.Should().Be(request.RelatedEntityType);
        row.RelatedEntityId.Should().Be(request.RelatedEntityId);
        row.Body.Should().Be("Bala asked about \"Q4 plan\"");
        _deliveries.Deliveries.Select(d => d.Channel).Should().BeEquivalentTo([NotificationChannels.InApp, NotificationChannels.Tray]);
        var delivery = _deliveries.Deliveries.Single(d => d.Channel == NotificationChannels.InApp);
        delivery.Status.Should().Be(NotificationDeliveryStatus.AvailableInInbox);
        delivery.NotificationId.Should().Be(row.Id);
        _enqueued.Should().BeEmpty();
        // ...and the open web app is told after that commit, so the badge updates at once.
        _webPushes.Should().ContainSingle().Which.Should().Be(new NotificationWebRealtimePayload(_tenant, _recipient, row.Id));
    }

    private void OpenTab(bool open = true) => _webApp.Setup(w => w.IsConnected(_tenant, _recipient)).Returns(open);

    private NotificationDelivery TrayDelivery(Guid eventId)
        => _deliveries.Deliveries.Single(d => d.EventId == eventId && d.Channel == NotificationChannels.Tray);

    [Fact]
    public async Task OpenTab_AlertsAlone_AndTheTraySkipSaysWhy()
    {
        OpenTab();
        var request = Request();

        await Build().EnqueueAsync(request);

        _webPushes.Should().ContainSingle();
        _trayPushes.Should().BeEmpty();
        var tray = TrayDelivery(request.EventId);
        tray.Status.Should().Be(NotificationDeliveryStatus.Skipped);
        tray.StatusReason.Should().Be("web_app_open");
        tray.CompletedAt.Should().Be(Now);
    }

    [Fact]
    public async Task ClosedTab_TheNextNotificationGoesToTheTray()
    {
        OpenTab();
        await Build().EnqueueAsync(Request());
        OpenTab(false);
        var next = Request();

        await Build().EnqueueAsync(next);

        _trayPushes.Should().ContainSingle();
        TrayDelivery(next.EventId).Status.Should().Be(NotificationDeliveryStatus.Pending);
    }

    private void TrayOnline() => _trays.Setup(t => t.IsConnected(_tenant, _recipient)).Returns(true);

    private void WebPushOn(bool subscribed)
    {
        _webPush.SetupGet(w => w.IsEnabled).Returns(true);
        _webPush.Setup(w => w.CanReachAsync(_tenant, _recipient, It.IsAny<CancellationToken>())).ReturnsAsync(subscribed);
    }

    private async Task<(NotificationDelivery Tray, NotificationDelivery WebPush)> DispatchPopupsAsync()
    {
        var request = Request();
        await Build().EnqueueAsync(request);
        return (TrayDelivery(request.EventId), _deliveries.Deliveries.Single(d => d.Channel == NotificationChannels.WebPush));
    }

    [Fact]
    public async Task OpenTab_SilencesTheTrayAndWebPush()
    {
        OpenTab();
        TrayOnline();
        WebPushOn(subscribed: true);

        var (tray, webPush) = await DispatchPopupsAsync();

        (tray.Status, tray.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "web_app_open"));
        (webPush.Status, webPush.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "web_app_open"));
        _trayPushes.Should().BeEmpty();
        _enqueued.Should().BeEmpty();
    }

    [Fact]
    public async Task NoTab_TrayOnline_AlertsOnTheTrayOnly()
    {
        TrayOnline();
        WebPushOn(subscribed: true);

        var (tray, webPush) = await DispatchPopupsAsync();

        tray.Status.Should().Be(NotificationDeliveryStatus.Pending);
        (webPush.Status, webPush.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "tray_online"));
        _trayPushes.Should().ContainSingle();
        _enqueued.Should().BeEmpty();
    }

    [Fact]
    public async Task NothingOnline_SendsWebPush_AndTheTrayDoesNotRepeatItLater()
    {
        WebPushOn(subscribed: true);

        var (tray, webPush) = await DispatchPopupsAsync();

        webPush.Status.Should().Be(NotificationDeliveryStatus.Pending);
        webPush.Title.Should().Be("Approval needed");
        webPush.NotificationId.Should().Be(_inboxRows.Single().Id);
        webPush.ExpiresAt.Should().Be(Now.Add(NotificationOrchestrator.PopupExpiry));
        (tray.Status, tray.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "sent_by_web_push"));
        _enqueued.Should().ContainSingle(p => p.DeliveryId == webPush.Id);
        _trayPushes.Should().BeEmpty();
    }

    [Fact]
    public async Task NothingOnline_AndNoSubscribedBrowser_WaitsForTheTray()
    {
        WebPushOn(subscribed: false);

        var (tray, webPush) = await DispatchPopupsAsync();

        tray.Status.Should().Be(NotificationDeliveryStatus.Pending);
        (webPush.Status, webPush.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "no_subscribed_browser"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PopupsTurnedOffByTheUser_AlertsNowhereButTheInbox(bool trayOnline)
    {
        if (trayOnline)
            TrayOnline();
        WebPushOn(subscribed: true);
        _preferences.Setup(p => p.GetAsync(_tenant, _recipient, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserNotificationPreference { TenantId = _tenant, UserId = _recipient, DesktopEnabled = false });

        var (tray, webPush) = await DispatchPopupsAsync();

        (tray.Status, tray.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "popups_off"));
        (webPush.Status, webPush.StatusReason).Should().Be((NotificationDeliveryStatus.Skipped, "popups_off"));
        _trayPushes.Should().BeEmpty();
        _enqueued.Should().BeEmpty();
        _inboxRows.Should().ContainSingle();
    }

    [Fact]
    public async Task TrayTurnedOffByTheCompany_DoesNotHoldBackWebPush()
    {
        TrayOnline();
        WebPushOn(subscribed: true);
        Route(NotificationChannels.InApp | NotificationChannels.WebPush);

        await Build().EnqueueAsync(Request());

        _deliveries.Deliveries.Single(d => d.Channel == NotificationChannels.WebPush).Status.Should().Be(NotificationDeliveryStatus.Pending);
    }

    [Fact]
    public async Task OpenTab_ThatWouldNotAlert_DoesNotSilenceTheTray()
    {
        // The company turned the in-app channel off for this event, so the tab never hears of it.
        OpenTab();
        Route(NotificationChannels.Tray);
        var request = Request();

        await Build().EnqueueAsync(request);

        _trayPushes.Should().ContainSingle();
        TrayDelivery(request.EventId).Status.Should().Be(NotificationDeliveryStatus.Pending);
    }

    [Fact]
    public async Task InAppDisabledOnTheTemplate_StillSuppressesTheInboxRow()
    {
        _template.InAppEnabled = false;

        await Build().EnqueueAsync(Request());

        _inboxRows.Should().BeEmpty();
        _deliveries.Deliveries.Should().ContainSingle(d => d.Status == NotificationDeliveryStatus.Skipped && d.StatusReason == "in_app_disabled");
        _webPushes.Should().BeEmpty();
    }

    [Fact]
    public async Task InAppOff_EmailOn_StillQueuesEmail()
    {
        Route(NotificationChannels.Email);

        await Build().EnqueueAsync(Request());

        _deliveries.Deliveries.Should().ContainSingle();
        var email = _deliveries.Deliveries[0];
        email.Channel.Should().Be(NotificationChannels.Email);
        email.EmailSubject.Should().Be("Approval needed");
        email.EmailHtml.Should().Contain("Bala asked about");
        _enqueued.Should().ContainSingle(p => p.DeliveryId == email.Id);
    }

    [Fact]
    public async Task Tray_IsHeldForThePollingClient_WithAnExpiry()
    {
        Route(NotificationChannels.Tray);

        await Build().EnqueueAsync(Request());

        var tray = _deliveries.Deliveries.Should().ContainSingle().Subject;
        tray.Channel.Should().Be(NotificationChannels.Tray);
        tray.Title.Should().Be("Approval needed");
        tray.ExpiresAt.Should().Be(Now.Add(NotificationOrchestrator.PopupExpiry));
        _enqueued.Should().BeEmpty("the tray collects its own deliveries");
        // ...but is woken after commit, instead of waiting for its slow fallback poll.
        _trayPushes.Should().ContainSingle(p => p.TenantId == _tenant && p.UserId == _recipient);
    }

    [Fact]
    public async Task NoTrayChannel_SendsNoTrayWakeUp()
    {
        Route(NotificationChannels.InApp | NotificationChannels.Email);

        await Build().EnqueueAsync(Request());

        _trayPushes.Should().BeEmpty();
    }

    [Fact]
    public async Task RepeatedSameEvent_YieldsOneRecordPerChannel()
    {
        Route(NotificationChannels.InApp | NotificationChannels.Email | NotificationChannels.Tray);
        var eventId = Guid.NewGuid();

        await Build().EnqueueAsync(Request(eventId));
        await Build().EnqueueAsync(Request(eventId));

        _deliveries.Deliveries.Should().HaveCount(3);
        _deliveries.Deliveries.Select(d => d.Channel).Should().OnlyHaveUniqueItems();
        _inboxRows.Should().ContainSingle();
        _enqueued.Should().ContainSingle(); // email only
        _webPushes.Should().ContainSingle();
    }

    [Fact]
    public async Task RenderedContent_IsCapturedAtEnqueue_SoLaterPublishesDoNotChangeIt()
    {
        await Build().EnqueueAsync(Request());
        var versionAtEnqueue = _template.ActiveVersionId;

        Publish(_template, "Changed wording", "Totally different");

        _deliveries.Deliveries.Should().NotBeEmpty().And.AllSatisfy(delivery =>
        {
            delivery.Title.Should().Be("Approval needed");
            delivery.Body.Should().Be("Bala asked about \"Q4 plan\"");
            delivery.TemplateVersionId.Should().Be(versionAtEnqueue);
        });
    }

    [Fact]
    public async Task TenantSelectedTemplate_IsUsed()
    {
        var friendly = Publish(new NotificationTemplate { Id = Guid.NewGuid(), Code = Event + ".friendly", EventKey = Event, Name = "Friendly" },
            "Hey, a quick approval", "{{actorName}} needs you");
        Route(NotificationChannels.InApp, friendly.Id);

        await Build().EnqueueAsync(Request());

        _deliveries.Deliveries.Single().Title.Should().Be("Hey, a quick approval");
    }

    [Fact]
    public async Task RenderFailure_RecordsFailedDeliveries_WithoutThrowingIntoTheBusinessTransaction()
    {
        Route(NotificationChannels.InApp | NotificationChannels.Email);
        var request = Request() with { Variables = new Dictionary<string, string>() }; // required actorName missing

        await Build().EnqueueAsync(request);

        _deliveries.Deliveries.Should().HaveCount(2).And.OnlyContain(d =>
            d.Status == NotificationDeliveryStatus.Failed && d.StatusReason == "render_failed");
        _enqueued.Should().BeEmpty();
    }

    [Fact]
    public async Task UnregisteredEvent_Throws()
    {
        var act = () => Build().EnqueueAsync(Request() with { EventKey = "not_registered" });

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }
}
