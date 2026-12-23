using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Contracts.SharedPlatform.Notifications;
using ONEVO.Application.Features.SharedPlatform.Notifications.Commands.MarkAllNotificationsRead;
using ONEVO.Application.Features.SharedPlatform.Notifications.Commands.MarkNotificationRead;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Commands.UpdateMyNotificationPreference;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Queries.GetMyNotificationPreference;
using ONEVO.Application.Features.SharedPlatform.Notifications.Queries.GetMyNotifications;
using ONEVO.Application.Features.SharedPlatform.Notifications.Queries.GetUnreadCount;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush.Commands;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush.Queries;

namespace ONEVO.Api.Controllers.Tenant.SharedPlatform;

[ApiController]
[Route("api/v1/notifications")]
[Authorize(Policy = "TenantPolicy")]
public class NotificationsController : ControllerBase
{
    private readonly IMediator _mediator;

    public NotificationsController(IMediator mediator) => _mediator = mediator;

    [HttpGet]
    public async Task<IActionResult> GetMine([FromQuery] bool unreadOnly = false, [FromQuery] int page = 1, CancellationToken ct = default)
    {
        var result = await _mediator.Send(new GetMyNotificationsQuery(unreadOnly, page), ct);
        return result.IsSuccess
            ? Ok(result.Value!.Select(n => n.ToViewModel()).ToList())
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetUnreadCountQuery(), ct);
        return result.IsSuccess
            ? Ok(new { count = result.Value })
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
    {
        var result = await _mediator.Send(new MarkNotificationReadCommand(id), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        var result = await _mediator.Send(new MarkAllNotificationsReadCommand(), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>The caller's own sound and popup choices; no permission code needed (self-service).</summary>
    [HttpGet("preferences/me")]
    public async Task<IActionResult> GetMyPreference(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetMyNotificationPreferenceQuery(), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>The key a browser needs to subscribe to popups; null when this server does not send them.</summary>
    [HttpGet("web-push/public-key")]
    public async Task<IActionResult> GetWebPushPublicKey(CancellationToken ct)
    {
        var result = await _mediator.Send(new GetWebPushPublicKeyQuery(), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>Registers the caller's own browser (self-service); safe to repeat.</summary>
    [HttpPost("web-push/subscriptions")]
    public async Task<IActionResult> SaveWebPushSubscription([FromBody] SaveWebPushSubscriptionCommand body, CancellationToken ct)
    {
        var result = await _mediator.Send(body, ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("web-push/subscriptions")]
    public async Task<IActionResult> DeleteWebPushSubscription([FromBody] DeleteWebPushSubscriptionCommand body, CancellationToken ct)
    {
        var result = await _mediator.Send(body, ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpPut("preferences/me")]
    public async Task<IActionResult> UpdateMyPreference([FromBody] UpdateMyNotificationPreferenceCommand body, CancellationToken ct)
    {
        var result = await _mediator.Send(body, ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }
}
