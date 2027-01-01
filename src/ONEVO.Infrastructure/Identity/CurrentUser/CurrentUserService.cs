using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Infrastructure.Identity.CurrentUser;

public class CurrentUserService : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    private readonly IBackgroundActor? _backgroundActor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor, IBackgroundActor? backgroundActor = null)
    {
        _httpContextAccessor = httpContextAccessor;
        _backgroundActor = backgroundActor;
    }

    /// <summary>Whom a background job acts for. A web request always uses its own signed-in user.</summary>
    private ICurrentUser? Actor => _httpContextAccessor.HttpContext is null ? _backgroundActor?.User : null;

    public Guid UserId
    {
        get
        {
            if (Actor is { } actor)
                return actor.UserId;
            var value = _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(value, out var id) ? id : Guid.Empty;
        }
    }

    public Guid TenantId
    {
        get
        {
            if (Actor is { } actor)
                return actor.TenantId;
            var value = _httpContextAccessor.HttpContext?.User?.FindFirstValue("tenant_id");
            return Guid.TryParse(value, out var id) ? id : Guid.Empty;
        }
    }

    public string Email
        => Actor?.Email ?? _httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.Email) ?? string.Empty;

    public IReadOnlyList<string> Permissions
    {
        get
        {
            if (Actor is { } actor)
                return actor.Permissions;
            var claims = _httpContextAccessor.HttpContext?.User?.FindAll("permission");
            return claims?.Select(c => c.Value).ToList() ?? [];
        }
    }

    public bool HasPermission(string permission)
        => Actor?.HasPermission(permission) ?? Permissions.Contains(permission);

    public bool IsAuthenticated
        => Actor?.IsAuthenticated ?? _httpContextAccessor.HttpContext?.User?.Identity?.IsAuthenticated ?? false;

    public string? SessionBinding
        => _httpContextAccessor.HttpContext?.User?.FindFirstValue("csrf_token_hash");

    public DateTimeOffset? SessionExpiresAt
    {
        get
        {
            var value = _httpContextAccessor.HttpContext?.User?.FindFirstValue("session_expires_at");
            return DateTimeOffset.TryParse(value, out var expiresAt) ? expiresAt : null;
        }
    }

    public Guid? SessionId
    {
        get
        {
            var value = _httpContextAccessor.HttpContext?.User?.FindFirstValue("session_id");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }

    public Guid? LegalEntityId
    {
        get
        {
            if (Actor is { } actor)
                return actor.LegalEntityId;
            var value = _httpContextAccessor.HttpContext?.User?.FindFirstValue("legal_entity_id");
            return Guid.TryParse(value, out var id) ? id : null;
        }
    }
}
