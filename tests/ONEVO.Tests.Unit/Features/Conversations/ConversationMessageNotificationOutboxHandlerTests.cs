using System.Text.Json;
using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Conversations.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.SharedPlatform.Notifications.Delivery;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.Conversations.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Conversations;

public class ConversationMessageNotificationOutboxHandlerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly InMemoryConversationRepository _conversations = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly NotificationTestFakes.FakeDeliveryRepository _deliveries = new();
    private readonly Mock<INotificationOrchestrator> _orchestrator = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Mock<IWebAppConnectionPresence> _webApp = new();
    private readonly Mock<IUserNotificationPreferenceRepository> _preferences = new();
    private bool _popupsOff;
    private readonly List<NotificationDispatchRequest> _sent = [];
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _conversation = Guid.NewGuid();
    private readonly Guid _author = Guid.NewGuid();
    private readonly Guid _reader = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();
    private readonly Dictionary<Guid, Employee> _people;
    private DateTimeOffset _now = Start;

    public ConversationMessageNotificationOutboxHandlerTests()
    {
        _people = new[] { _author, _reader, _other }.ToDictionary(
            id => id, id => new Employee { Id = id, TenantId = _tenant, UserId = Guid.NewGuid(), EmploymentStatusId = EmploymentStatusIds.Active });
        _employees.Setup(e => e.ListByIdsAsync(_tenant, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) => _people.Where(p => ids.Contains(p.Key)).ToDictionary());
        _clock.SetupGet(c => c.UtcNow).Returns(() => _now);
        // Like the real orchestrator: what it sends is a delivery the next message can see.
        _orchestrator.Setup(o => o.EnqueueAsync(It.IsAny<NotificationDispatchRequest>(), It.IsAny<CancellationToken>()))
            .Callback<NotificationDispatchRequest, CancellationToken>((r, _) =>
            {
                _sent.Add(r);
                _deliveries.Deliveries.Add(new NotificationDelivery
                {
                    Id = Guid.NewGuid(), TenantId = r.TenantId, EventId = r.EventId, EventKey = r.EventKey, RecipientUserId = r.RecipientUserId,
                    Channel = NotificationChannels.Tray, RelatedEntityId = r.RelatedEntityId, CreatedAt = _now,
                    Status = _popupsOff || _webApp.Object.IsConnected(r.TenantId, r.RecipientUserId) ? NotificationDeliveryStatus.Skipped : NotificationDeliveryStatus.Pending
                });
            })
            .Returns(Task.CompletedTask);
    }

    private async Task<ConversationMessage> PostAsync(ItemRef? subject = null, string body = "<p>Hello <b>all</b></p>", bool retracted = false)
    {
        var message = new ConversationMessage
        {
            Id = Guid.NewGuid(), TenantId = _tenant, ConversationId = _conversation, AuthorEmployeeId = _author,
            BodyHtml = body, CreatedAt = _now, DeletedAt = retracted ? _now : null
        };
        await _conversations.AddMessageAsync(message, []);
        var payload = new ConversationMessageNotificationPayload(
            _tenant, _conversation, message.Id, subject ?? Design, "Design", "Bala", [_reader, _other]);
        await new ConversationMessageNotificationOutboxHandler(
                _conversations, _employees.Object, _deliveries, _orchestrator.Object, _clock.Object, _webApp.Object, _preferences.Object)
            .HandleAsync(JsonSerializer.Serialize(payload), default);
        return message;
    }

    private static readonly ItemRef Design = new("group", "group", Guid.NewGuid());

    private IEnumerable<Guid> SentTo => _sent.Select(s => _people.Values.Single(p => p.UserId == s.RecipientUserId).Id);

    [Fact]
    public async Task Alerts_everyone_else_with_the_text_and_a_link_to_the_chat()
    {
        var message = await PostAsync();

        SentTo.Should().BeEquivalentTo([_reader, _other]);
        var sent = _sent[0];
        sent.EventKey.Should().Be("conversation_message_received");
        sent.EventId.Should().Be(message.Id);
        sent.Variables.Should().Contain("actorName", "Bala").And.Contain("itemTitle", "Design").And.Contain("preview", "Hello all");
        sent.RelatedEntityType.Should().Be("inbox:group:group");
        sent.RelatedEntityId.Should().Be(Design.Id);
    }

    [Fact]
    public async Task A_burst_alerts_once_and_the_next_minute_alerts_again()
    {
        for (var i = 0; i < 10; i++)
        {
            await PostAsync();
            _now = _now.AddSeconds(5);
        }
        _sent.Should().HaveCount(2, "one per person");

        _now = Start.AddSeconds(61);
        await PostAsync();
        _sent.Should().HaveCount(4);
    }

    [Fact]
    public async Task An_open_tab_adds_one_skipped_row_per_minute_and_closing_it_hands_over_to_the_tray_at_once()
    {
        _webApp.Setup(w => w.IsConnected(_tenant, It.IsAny<Guid>())).Returns(true);
        await PostAsync();
        await PostAsync();
        _sent.Should().HaveCount(2, "one skipped row per person, not per message");

        _webApp.Setup(w => w.IsConnected(_tenant, It.IsAny<Guid>())).Returns(false);
        await PostAsync();
        await PostAsync();

        _sent.Should().HaveCount(4, "the tab alerted before; the tray now alerts once");
    }

    [Fact]
    public async Task Popups_turned_off_add_one_skipped_row_per_minute_not_one_per_message()
    {
        _popupsOff = true;
        _preferences.Setup(p => p.GetAsync(_tenant, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserNotificationPreference { DesktopEnabled = false });

        await PostAsync();
        await PostAsync();

        _sent.Should().HaveCount(2);
    }

    [Fact]
    public void The_open_web_app_alerts_about_chat_messages_itself()
        => NotificationEventCatalog.Get(NotificationEventCatalog.ConversationMessageReceivedEventKey).WebAppAlertsItself.Should().BeTrue();

    [Fact]
    public async Task Another_chat_alerts_at_once()
    {
        await PostAsync();
        await PostAsync(new ItemRef("direct", "direct", Guid.NewGuid()));

        _sent.Should().HaveCount(4);
    }

    [Fact]
    public async Task Skips_who_muted_the_chat_and_who_already_read_the_message()
    {
        await _conversations.SetMutedAsync(_tenant, _reader, _conversation, true);
        await _conversations.AddParticipantIfMissingAsync(new ConversationParticipant
        {
            Id = Guid.NewGuid(), TenantId = _tenant, ConversationId = _conversation, EmployeeId = _other, LastReadAt = _now.AddSeconds(1)
        });

        await PostAsync();

        _sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Skips_a_deleted_message_and_people_who_left_the_company()
    {
        await PostAsync(retracted: true);
        _sent.Should().BeEmpty();

        _people[_reader].EmploymentStatusId = EmploymentStatusIds.Active + 1;
        await PostAsync();
        SentTo.Should().Equal(_other);
    }

    [Fact]
    public async Task A_message_with_only_files_says_so()
    {
        await PostAsync(body: string.Empty);

        _sent[0].Variables["preview"].Should().Be("Sent a file");
    }
}
