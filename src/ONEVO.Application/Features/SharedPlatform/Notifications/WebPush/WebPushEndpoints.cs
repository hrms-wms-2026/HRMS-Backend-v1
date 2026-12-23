namespace ONEVO.Application.Features.SharedPlatform.Notifications.WebPush;

/// <summary>
/// Addresses this server may send a push to. The endpoint comes from the client, so without this list a signed-in user
/// could make the server call any address, including internal ones.
/// </summary>
public static class WebPushEndpoints
{
    private static readonly string[] Hosts = ["fcm.googleapis.com", "jmt17.google.com", "web.push.apple.com"];
    private static readonly string[] HostSuffixes = [".push.services.mozilla.com", ".notify.windows.com", ".push.apple.com"];

    public static bool IsAllowed(string? endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
            && (Hosts.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase)
                || HostSuffixes.Any(suffix => uri.IdnHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)));
}
