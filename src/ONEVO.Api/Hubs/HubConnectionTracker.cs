using System.Collections.Concurrent;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Infrastructure.SharedState;

namespace ONEVO.Api.Hubs;

/// <summary>
/// Live connections to one hub, one entry per connection (a reconnect can open the new connection before the old one's
/// disconnect is processed, so presence lasts until the last connection closes).
/// <para>
/// Task 21: with Redis configured, each connection is also written to <see cref="ISharedPresenceStore"/> and
/// refreshed by <see cref="HubPresenceRefresher"/>, so a connection to instance A counts as present on instance B.
/// If Redis cannot be asked, the answer is "not connected here".
/// </para>
/// </summary>
public abstract class HubConnectionTracker(PresenceHub hub, ISharedPresenceStore? shared)
{
    private readonly ConcurrentDictionary<(Guid TenantId, Guid UserId), ConcurrentDictionary<string, byte>> _byUser = new();

    public PresenceHub Hub => hub;

    public bool IsConnected(Guid tenantId, Guid userId)
    {
        if (_byUser.TryGetValue((tenantId, userId), out var local) && !local.IsEmpty)
            return true;
        return shared?.IsConnected(hub, tenantId, userId) == true;
    }

    public void Connected(Guid tenantId, Guid userId, string connectionId)
    {
        _byUser.GetOrAdd((tenantId, userId), _ => new ConcurrentDictionary<string, byte>())[connectionId] = 0;
        shared?.Connected(hub, tenantId, userId, connectionId);
    }

    public void Disconnected(Guid tenantId, Guid userId, string connectionId)
    {
        if (_byUser.TryGetValue((tenantId, userId), out var local))
            local.TryRemove(connectionId, out _);
        shared?.Disconnected(hub, tenantId, userId, connectionId);
    }

    /// <summary>This instance's live connections, for the shared-presence refresh.</summary>
    public IReadOnlyList<(Guid TenantId, Guid UserId, string ConnectionId)> LocalConnections()
        => _byUser.SelectMany(user => user.Value.Keys.Select(id => (user.Key.TenantId, user.Key.UserId, id))).ToList();
}

/// <summary>Open web app tabs (<see cref="InboxHub"/>). When Redis cannot be asked, a tab on another instance is missed
/// and the tray alerts as well: a double alert, never a lost one.</summary>
public sealed class WebAppConnectionTracker(ISharedPresenceStore? shared = null)
    : HubConnectionTracker(PresenceHub.WebApp, shared), IWebAppConnectionPresence;

/// <summary>Keeps this instance's hub connections alive in the shared presence store (Redis only).</summary>
public sealed class HubPresenceRefresher(
    TrayConnectionTracker trays, WebAppConnectionTracker tabs, ISharedPresenceStore shared) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(RedisPresenceStore.ConnectionRefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                foreach (var tracker in new HubConnectionTracker[] { trays, tabs })
                    shared.RefreshConnections(tracker.Hub, tracker.LocalConnections());
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }
}
