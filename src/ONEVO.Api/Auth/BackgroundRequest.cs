using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace ONEVO.Api.Auth;

/// <summary>
/// Requests the browser makes on its own, such as the admin support bell polling every 60 seconds (DEC-060 option A).
/// They are still authenticated, so an ended session still gets 401, but they never extend the session: an admin
/// tab left open with nobody using it must still reach the 30-minute idle timeout (security finding F-03).
/// The admin console (`support-tickets.service.ts`) sends the same header name, so a change here must ship with it.
/// </summary>
public static class BackgroundRequest
{
    public const string HeaderName = "X-Background-Request";

    public static bool IsBackground(HttpRequest request) => request.Headers.ContainsKey(HeaderName);

    /// <summary>CookieAuthenticationEvents.OnCheckSlidingExpiration: no sliding renewal for a background request.</summary>
    public static Task SkipSlidingRenewal(CookieSlidingExpirationContext context)
    {
        if (IsBackground(context.Request))
            context.ShouldRenew = false;
        return Task.CompletedTask;
    }
}
