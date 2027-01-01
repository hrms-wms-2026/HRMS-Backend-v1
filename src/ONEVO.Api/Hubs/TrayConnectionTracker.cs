using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Infrastructure.SharedState;

namespace ONEVO.Api.Hubs;

/// <summary>
/// Live tray connections (<see cref="AgentCommandsHub"/>). If Redis cannot be asked, the answer is "not connected
/// here": TrayPresenceEnforcementMiddleware then falls back to the device's persisted HTTP heartbeat (LastSeenAt within
/// the grace period), which also covers trays connected to another instance - so a Redis outage neither blocks those
/// users nor lets anyone skip the check.
/// </summary>
public sealed class TrayConnectionTracker(ISharedPresenceStore? shared = null)
    : HubConnectionTracker(PresenceHub.Tray, shared), ITrayConnectionPresence;
