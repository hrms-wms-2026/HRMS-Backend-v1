using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.SharedPlatform.Notifications.Realtime;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;

public class NotificationWebRealtimeOutboxHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 9, 30, 0, TimeSpan.Zero);

    private readonly Mock<INotificationRepository> _notifications = new();
    private readonly Mock<IInboxRealtimePublisher> _realtime = new();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _user = Guid.NewGuid();

    private NotificationWebRealtimeOutboxHandler Build()
        => new(_notifications.Object, _realtime.Object, NullLogger<NotificationWebRealtimeOutboxHandler>.Instance);

    private Notification Row()
    {
        var row = new Notification
        {
            Id = Guid.NewGuid(), TenantId = _tenant, RecipientUserId = _user, TemplateCode = "work_approval_requested",
            Title = "Approval needed", Body = "Bala asked about \"Q4 plan\"",
            RelatedEntityType = "work_approval_request", RelatedEntityId = Guid.NewGuid(), CreatedAt = Now
        };
        _notifications.Setup(n => n.GetTrackedByIdForRecipientAsync(_tenant, row.Id, _user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(row);
        return row;
    }

    private string Payload(Guid notificationId)
        => JsonSerializer.Serialize(new NotificationWebRealtimePayload(_tenant, _user, notificationId));

    [Fact]
    public void ConsumesTheWebRealtimeType()
        => Build().Type.Should().Be(OutboxMessageTypes.NotificationWebRealtime);

    [Fact]
    public async Task PushesTheCommittedRow_ToTheRecipientOnly()
    {
        var row = Row();

        await Build().HandleAsync(Payload(row.Id), default);

        _realtime.Verify(r => r.NotificationCreatedAsync(
            _tenant, _user,
            new NotificationRealtimeDto(row.Id, row.Title, row.Body, row.TemplateCode, row.RelatedEntityType, row.RelatedEntityId, Now),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RowNoLongerThere_PushesNothing()
    {
        await Build().HandleAsync(Payload(Guid.NewGuid()), default);

        _realtime.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PushFailure_DoesNotFailTheMessage()
    {
        var row = Row();
        _realtime.Setup(r => r.NotificationCreatedAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<NotificationRealtimeDto>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("hub down"));

        var act = () => Build().HandleAsync(Payload(row.Id), default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task EnqueueExtension_WritesTheRowsIds_NotItsContent()
    {
        var outbox = new Mock<IOutboxWriter>();
        var row = new Notification { Id = Guid.NewGuid(), TenantId = _tenant, RecipientUserId = _user, Title = "secret title" };

        await outbox.Object.EnqueueNotificationRealtimeAsync(row);

        outbox.Verify(o => o.EnqueueAsync(
            OutboxMessageTypes.NotificationWebRealtime, new NotificationWebRealtimePayload(_tenant, _user, row.Id),
            _tenant, It.IsAny<CancellationToken>()), Times.Once);
    }
}
