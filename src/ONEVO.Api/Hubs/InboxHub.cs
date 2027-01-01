using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ONEVO.Api.Hubs;

/// <summary>
/// Server → browser push for the Inbox and its conversations. Browsers connect with the normal tenant
/// session cookie (default TenantScheme), so no token travels in the query string. Each connection joins
/// only its own user group; every event is addressed to the recipients' user groups, which means a
/// conversation's events reach its current participants and nobody else (no client-joinable channels).
/// </summary>
[Authorize]
public sealed class InboxHub(WebAppConnectionTracker connections) : Hub
{
    public const string MessageCreated = "messageCreated";
    public const string ParticipantAdded = "participantAdded";
    public const string InboxChanged = "inboxChanged";
    public const string MessageUpdated = "messageUpdated";
    public const string MessageDeleted = "messageDeleted";
    public const string ParticipantRead = "participantRead";
    public const string MessageHidden = "messageHidden";
    public const string ParticipantRemoved = "participantRemoved";
    public const string NotificationsChanged = "notificationsChanged";

    public static string UserGroup(Guid tenantId, Guid userId) => $"inbox:{tenantId:D}:{userId:D}";

    public override async Task OnConnectedAsync()
    {
        if (!TryGetCaller(out var tenantId, out var userId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(tenantId, userId));
        // Present only once it can receive events: from here on this tab is the one that alerts the user.
        connections.Connected(tenantId, userId, Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (TryGetCaller(out var tenantId, out var userId))
            connections.Disconnected(tenantId, userId, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    private bool TryGetCaller(out Guid tenantId, out Guid userId)
    {
        userId = Guid.Empty;
        return Guid.TryParse(Context.User?.FindFirstValue("tenant_id"), out tenantId) && tenantId != Guid.Empty
            && Guid.TryParse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier), out userId) && userId != Guid.Empty;
    }
}
