using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush.Commands;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Infrastructure.Configuration;
using ONEVO.Infrastructure.Services.SharedPlatform.Notifications;
using Xunit;

namespace ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;

public class WebPushTests
{
    private const string Endpoint = "https://fcm.googleapis.com/fcm/send/browser-1";
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _user = Guid.NewGuid();
    private readonly FakeSubscriptions _subscriptions = new();
    private readonly Mock<IUserNotificationPreferenceRepository> _preferences = new();
    private readonly Mock<IWebPushSender> _sender = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    public WebPushTests()
    {
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _sender.SetupGet(s => s.PublicKey).Returns("key");
        _users.Setup(u => u.GetByIdAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = _user, IsActive = true });
        _currentUser.Setup(u => u.IsAuthenticated).Returns(true);
        _currentUser.Setup(u => u.TenantId).Returns(_tenant);
        _currentUser.Setup(u => u.UserId).Returns(_user);
    }

    private WebPushSubscription Subscribe(string endpoint = Endpoint, Guid? userId = null, DateTimeOffset? confirmedAt = null)
    {
        var (p256dh, auth) = BrowserKeys();
        var subscription = new WebPushSubscription
        {
            Id = Guid.NewGuid(), TenantId = _tenant, UserId = userId ?? _user, Endpoint = endpoint, P256dh = p256dh, Auth = auth,
            CreatedAt = Now, ConfirmedAt = confirmedAt ?? Now
        };
        _subscriptions.Rows.Add(subscription);
        return subscription;
    }

    private static (string P256dh, string Auth) BrowserKeys() => (NewKeyPair().Public, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)));

    private static (string Public, string Private) NewKeyPair()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return (Base64Url.EncodeToString([4, .. p.Q.X!, .. p.Q.Y!]), Base64Url.EncodeToString(p.D!));
    }

    // ---- Addresses the server may call ----

    [Theory]
    [InlineData(Endpoint, true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=abc", true)]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://fcm.googleapis.com:8443/abc", false)]
    [InlineData("https://fcm.googleapis.com@10.0.0.5/abc", false)]
    [InlineData("https://fcm.googleapis.com.evil.example/abc", false)]
    [InlineData("https://evilnotify.windows.com/abc", false)]
    [InlineData("https://localhost/abc", false)]
    [InlineData("https://169.254.169.254/latest/meta-data", false)]
    [InlineData("/relative", false)]
    [InlineData(null, false)]
    public void OnlyBrowserPushServices_AreAllowed(string? endpoint, bool allowed)
        => WebPushEndpoints.IsAllowed(endpoint).Should().Be(allowed);

    [Fact]
    public void Validator_AcceptsARealBrowser_AndRejectsBadKeys()
    {
        var validator = new SaveWebPushSubscriptionCommandValidator();
        var (p256dh, auth) = BrowserKeys();

        validator.Validate(new SaveWebPushSubscriptionCommand(Endpoint, p256dh, auth)).IsValid.Should().BeTrue();
        validator.Validate(new SaveWebPushSubscriptionCommand(Endpoint, "short", auth)).IsValid.Should().BeFalse();
        validator.Validate(new SaveWebPushSubscriptionCommand(Endpoint, p256dh, "not base64!")).IsValid.Should().BeFalse();
        validator.Validate(new SaveWebPushSubscriptionCommand(null!, null!, null!)).IsValid.Should().BeFalse();
    }

    // ---- Subscribing ----

    private SaveWebPushSubscriptionCommandHandler Save() => new(_currentUser.Object, _subscriptions, _unitOfWork.Object, _clock.Object);

    private DeleteWebPushSubscriptionCommandHandler Delete() => new(_currentUser.Object, _subscriptions, _unitOfWork.Object);

    [Fact]
    public async Task Save_AddsTheBrowser_AndSavingAgainKeepsOneRow()
    {
        await Save().Handle(new SaveWebPushSubscriptionCommand(Endpoint, "p", "a"), default);
        await Save().Handle(new SaveWebPushSubscriptionCommand(Endpoint, "p2", "a2"), default);

        _subscriptions.Rows.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { TenantId = _tenant, UserId = _user, Endpoint, P256dh = "p2", Auth = "a2", ConfirmedAt = Now });
    }

    [Fact]
    public async Task Save_OnASharedBrowser_MovesItToWhoeverSignedInLast()
    {
        Subscribe(userId: Guid.NewGuid());

        await Save().Handle(new SaveWebPushSubscriptionCommand(Endpoint, "p", "a"), default);

        _subscriptions.Rows.Should().ContainSingle().Which.UserId.Should().Be(_user);
    }

    [Fact]
    public async Task Save_OverTheLimit_DropsTheLongestUnseenBrowser()
    {
        for (var i = 0; i < SaveWebPushSubscriptionCommandHandler.MaxPerUser; i++)
            Subscribe($"{Endpoint}-{i}", confirmedAt: Now.AddDays(-i - 1));

        await Save().Handle(new SaveWebPushSubscriptionCommand(Endpoint, "p", "a"), default);

        _subscriptions.Rows.Should().HaveCount(SaveWebPushSubscriptionCommandHandler.MaxPerUser)
            .And.Contain(s => s.Endpoint == Endpoint)
            .And.NotContain(s => s.Endpoint == $"{Endpoint}-{SaveWebPushSubscriptionCommandHandler.MaxPerUser - 1}");
    }

    [Fact]
    public async Task Save_WhenAnotherTabSavedItFirst_Succeeds()
    {
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintConflictException(new InvalidOperationException()));

        (await Save().Handle(new SaveWebPushSubscriptionCommand(Endpoint, "p", "a"), default)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Delete_RemovesOnlyTheCallersOwnBrowser()
    {
        Subscribe();
        Subscribe(Endpoint + "-other", userId: Guid.NewGuid());

        await Delete().Handle(new DeleteWebPushSubscriptionCommand(Endpoint), default);
        var other = await Delete().Handle(new DeleteWebPushSubscriptionCommand(Endpoint + "-other"), default);

        other.IsSuccess.Should().BeTrue("the caller learns nothing about other people's browsers");
        _subscriptions.Rows.Should().ContainSingle().Which.Endpoint.Should().Be(Endpoint + "-other");
    }

    // ---- Who can be reached ----

    [Theory]
    [InlineData(true, true, null, true)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, null, false)]
    [InlineData(false, true, null, false)]
    public async Task Reach_NeedsKeysABrowserAndTheUsersWish(bool configured, bool subscribed, bool? desktopEnabled, bool expected)
    {
        _sender.SetupGet(s => s.PublicKey).Returns(configured ? "key" : null);
        if (subscribed)
            Subscribe();
        if (desktopEnabled is { } enabled)
            SetPreference(new UserNotificationPreference { DesktopEnabled = enabled });

        (await new WebPushReach(_sender.Object, _preferences.Object, _subscriptions).CanReachAsync(_tenant, _user)).Should().Be(expected);
    }

    private void SetPreference(UserNotificationPreference preference)
        => _preferences.Setup(p => p.GetAsync(_tenant, _user, It.IsAny<CancellationToken>())).ReturnsAsync(preference);

    // ---- Delivering ----

    private NotificationWebPushDeliveryHandler Handler()
        => new(_subscriptions, _preferences.Object, _users.Object, _sender.Object, _clock.Object);

    private NotificationDelivery Delivery(string eventKey = NotificationEventCatalog.FirstSliceEventKey) => new()
    {
        Id = Guid.NewGuid(), TenantId = _tenant, EventId = Guid.NewGuid(), EventKey = eventKey, RecipientUserId = _user,
        Channel = NotificationChannels.WebPush, Title = "Approval needed", Body = new string('x', 5000),
        RelatedEntityType = "work_approval_request", RelatedEntityId = Guid.NewGuid(), NotificationId = Guid.NewGuid(),
        CreatedAt = Now, ExpiresAt = Now.AddHours(24)
    };

    private void Answer(string endpoint, WebPushOutcome outcome, Action<string>? payload = null)
        => _sender.Setup(s => s.SendAsync(It.Is<WebPushSubscription>(x => x.Endpoint == endpoint), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Callback<WebPushSubscription, string, TimeSpan, CancellationToken>((_, json, _, _) => payload?.Invoke(json))
            .ReturnsAsync(outcome);

    [Fact]
    public async Task Deliver_SendsToEveryBrowser_AndForgetsTheOnesThatAreGone()
    {
        var working = Subscribe();
        Subscribe(Endpoint + "-old");
        string? sent = null;
        Answer(Endpoint, WebPushOutcome.Accepted, json => sent = json);
        Answer(Endpoint + "-old", WebPushOutcome.Gone);
        var delivery = Delivery();

        await Handler().DeliverAsync(delivery, default);

        delivery.Status.Should().Be(NotificationDeliveryStatus.ProviderAccepted);
        working.LastSuccessAt.Should().Be(Now);
        _subscriptions.Rows.Should().ContainSingle().Which.Should().BeSameAs(working);
        sent!.Length.Should().BeLessThan(3000, "a push message holds about 4 KB");
        var json = JsonDocument.Parse(sent).RootElement;
        json.GetProperty("title").GetString().Should().Be("Approval needed");
        json.GetProperty("notificationId").GetGuid().Should().Be(delivery.NotificationId!.Value);
        json.GetProperty("silent").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Deliver_ChatMessages_ShareOneTagPerChat_AndSoundOffIsSilent()
    {
        Subscribe();
        SetPreference(new UserNotificationPreference { SoundEnabled = false });
        string? sent = null;
        Answer(Endpoint, WebPushOutcome.Accepted, json => sent = json);
        var delivery = Delivery(NotificationEventCatalog.ConversationMessageReceivedEventKey);

        await Handler().DeliverAsync(delivery, default);

        var json = JsonDocument.Parse(sent!).RootElement;
        json.GetProperty("tag").GetString().Should().Be(delivery.RelatedEntityId.ToString());
        json.GetProperty("silent").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Deliver_WhenThePushServiceIsDown_RetriesUntilTheLastAttempt()
    {
        Subscribe();
        Answer(Endpoint, WebPushOutcome.Retry);
        var delivery = Delivery();

        await Handler().Invoking(h => h.DeliverAsync(delivery, default)).Should().ThrowAsync<NotificationDeliveryRetryException>();
        delivery.Status.Should().Be(NotificationDeliveryStatus.Pending);

        delivery.AttemptCount = NotificationWebPushDeliveryHandler.MaxAttempts - 1;
        await Handler().DeliverAsync(delivery, default);
        delivery.Status.Should().Be(NotificationDeliveryStatus.Failed);
    }

    [Fact]
    public async Task Deliver_WhenOneBrowserGotIt_DoesNotRetryTheOther()
    {
        Subscribe();
        Subscribe(Endpoint + "-busy");
        Answer(Endpoint, WebPushOutcome.Accepted);
        Answer(Endpoint + "-busy", WebPushOutcome.Retry);
        var delivery = Delivery();

        await Handler().DeliverAsync(delivery, default);

        delivery.Status.Should().Be(NotificationDeliveryStatus.ProviderAccepted);
    }

    [Fact]
    public async Task Deliver_WithoutABrowser_IsSkipped()
    {
        var delivery = Delivery();

        await Handler().DeliverAsync(delivery, default);

        delivery.Status.Should().Be(NotificationDeliveryStatus.Skipped);
        delivery.StatusReason.Should().Be("no_subscribed_browser");
    }

    [Fact]
    public async Task Deliver_ToADeactivatedUserOrTooLate_SendsNothing()
    {
        Subscribe();
        var late = Delivery();
        late.ExpiresAt = Now;
        await Handler().DeliverAsync(late, default);

        _users.Setup(u => u.GetByIdAsync(_user, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = _user, IsActive = false });
        var deactivated = Delivery();
        await Handler().DeliverAsync(deactivated, default);

        late.Status.Should().Be(NotificationDeliveryStatus.Expired);
        deactivated.StatusReason.Should().Be("recipient_not_active");
        _sender.Verify(s => s.SendAsync(It.IsAny<WebPushSubscription>(), It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- Talking to the push service ----

    private sealed class StubHttp(HttpStatusCode status) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpRequestMessage? Request { get; private set; }
        public byte[] Body { get; private set; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = await request.Content!.ReadAsByteArrayAsync(ct);
            return new HttpResponseMessage(status) { RequestMessage = request, Content = new StringContent("") };
        }
    }

    private static WebPushSender Sender(StubHttp http, bool configured = true)
    {
        var (publicKey, privateKey) = NewKeyPair();
        return new WebPushSender(http, Options.Create(new WebPushOptions
        {
            PublicKey = publicKey, PrivateKey = configured ? privateKey : null, Subject = "mailto:ops@example.test"
        }), NullLogger<WebPushSender>.Instance);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created, WebPushOutcome.Accepted)]
    [InlineData(HttpStatusCode.Gone, WebPushOutcome.Gone)]
    [InlineData(HttpStatusCode.NotFound, WebPushOutcome.Gone)]
    [InlineData(HttpStatusCode.TooManyRequests, WebPushOutcome.Retry)]
    [InlineData(HttpStatusCode.ServiceUnavailable, WebPushOutcome.Retry)]
    [InlineData(HttpStatusCode.Forbidden, WebPushOutcome.Rejected)]
    public async Task Sender_MapsThePushServicesAnswer(HttpStatusCode status, WebPushOutcome expected)
    {
        var http = new StubHttp(status);

        var outcome = await Sender(http).SendAsync(Subscribe(), """{"title":"Approval needed"}""", TimeSpan.FromMinutes(5), default);

        outcome.Should().Be(expected);
        http.Request!.Headers.Authorization!.Scheme.Should().BeEquivalentTo("vapid");
        http.Request.Headers.GetValues("TTL").Should().Equal("300");
        System.Text.Encoding.UTF8.GetString(http.Body).Should().NotContain("Approval", "the content is encrypted for the browser");
    }

    [Fact]
    public async Task Sender_WithoutAllKeys_IsOff_AndNeverCallsOtherAddresses()
    {
        var http = new StubHttp(HttpStatusCode.Created);

        Sender(http, configured: false).PublicKey.Should().BeNull();
        (await Sender(http).SendAsync(Subscribe("https://10.0.0.5/x"), "{}", TimeSpan.FromMinutes(5), default)).Should().Be(WebPushOutcome.Rejected);
        http.Request.Should().BeNull();
    }

    private sealed class FakeSubscriptions : IWebPushSubscriptionRepository
    {
        public List<WebPushSubscription> Rows { get; } = [];

        public Task<bool> ExistsForUserAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
            => Task.FromResult(Rows.Any(s => s.TenantId == tenantId && s.UserId == userId));
        public Task<IReadOnlyList<WebPushSubscription>> ListTrackedAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<WebPushSubscription>>(Rows.Where(s => s.TenantId == tenantId && s.UserId == userId)
                .OrderByDescending(s => s.ConfirmedAt).ToList());
        public Task<WebPushSubscription?> GetTrackedByEndpointAsync(Guid tenantId, string endpoint, CancellationToken ct = default)
            => Task.FromResult(Rows.FirstOrDefault(s => s.TenantId == tenantId && s.Endpoint == endpoint));
        public Task AddAsync(WebPushSubscription subscription, CancellationToken ct = default) { Rows.Add(subscription); return Task.CompletedTask; }
        public void Remove(WebPushSubscription subscription) => Rows.Remove(subscription);
    }
}
