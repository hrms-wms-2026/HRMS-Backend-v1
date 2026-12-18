using ONEVO.Domain.Features.Auth.Entities;

namespace ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;

/// <summary>A role a user should hold because one of their active primary positions has an
/// active access template for it.</summary>
public sealed record PositionRoleGrant(Guid UserId, Guid RoleId, Guid PositionId, Guid AccessTemplateId);

/// <summary>A user the position-role backfill should look at: they hold a position with an access
/// template, or they already have a role row that came from a position.</summary>
public sealed record PositionRoleSyncCandidate(Guid TenantId, Guid UserId);

/// <summary>Reads and writes for keeping position-sourced user_roles rows in step with the
/// positions people hold (see <c>PositionRoleSync</c>).</summary>
public interface IPositionRoleSyncRepository
{
    /// <summary>The roles granted by the active access templates of the users' active
    /// PrimaryEmployment assignments, for every employee record of each user in the tenant.</summary>
    Task<IReadOnlyList<PositionRoleGrant>> ListGrantsForUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>(UserId, PositionId) of the users' planned PrimaryEmployment seats: an invited
    /// employee who has not accepted yet, or a position change waiting for approval.</summary>
    Task<IReadOnlyList<(Guid UserId, Guid PositionId)>> ListPlannedPositionsForUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>Every user_roles row of these users, direct and position-sourced, tracked so
    /// changes go through SaveChanges (and its session-cache invalidation).</summary>
    Task<IReadOnlyList<UserRole>> ListUserRolesTrackedAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    /// <summary>The user ids of the position's active PrimaryEmployment holders.</summary>
    Task<IReadOnlyList<Guid>> ListHolderUserIdsAsync(
        Guid tenantId, Guid positionId, CancellationToken ct = default);

    /// <summary>Across every tenant (call in admin mode): users the backfill should reconcile.</summary>
    Task<IReadOnlyList<PositionRoleSyncCandidate>> ListBackfillCandidatesAsync(CancellationToken ct = default);

    /// <summary>Role names and user emails for a backfill report.</summary>
    Task<(IReadOnlyDictionary<Guid, string> RoleNames, IReadOnlyDictionary<Guid, string> UserEmails)> DescribeAsync(
        IReadOnlyCollection<Guid> roleIds, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default);

    Task AddAsync(UserRole userRole, CancellationToken ct = default);

    void Remove(UserRole userRole);
}
