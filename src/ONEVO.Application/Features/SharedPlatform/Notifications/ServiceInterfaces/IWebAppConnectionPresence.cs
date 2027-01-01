namespace ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;

/// <summary>
/// Whether the user has the web app open: at least one tab, on any device, holds a live InboxHub connection. That tab
/// alerts the user itself, so no other channel alerts too (DEC-251). It does not say whether the tab is visible.
/// </summary>
public interface IWebAppConnectionPresence
{
    bool IsConnected(Guid tenantId, Guid userId);
}
