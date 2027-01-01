namespace ONEVO.Application.Common.ServiceInterfaces;

/// <summary>Lets a background job run the same commands as the screens on behalf of the person who asked for the work.
/// Scoped: it applies only to the service scope it was set in, and never to a web request, which always has its own
/// signed-in user.</summary>
public interface IBackgroundActor
{
    ICurrentUser? User { get; }
    void ActAs(BackgroundActorUser user);
}

/// <param name="Permissions">What the person may do now, resolved when the work runs and not when it was asked for.</param>
public sealed record BackgroundActorUser(
    Guid UserId, Guid TenantId, string Email, IReadOnlyList<string> Permissions, Guid? LegalEntityId) : ICurrentUser
{
    public bool IsAuthenticated => true;

    public bool HasPermission(string permission) =>
        Permissions.Contains(permission) || Permissions.Contains(Authorization.PermissionCatalog.SuperAdmin);
}
