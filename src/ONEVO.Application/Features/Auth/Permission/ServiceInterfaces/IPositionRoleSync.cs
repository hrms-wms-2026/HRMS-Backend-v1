namespace ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;

public enum PositionRoleChangeKind
{
    /// <summary>The user did not hold the role; a position-sourced row was added.</summary>
    Added,

    /// <summary>The position-sourced row's role is no longer granted by any position the user holds.</summary>
    Removed,

    /// <summary>The role is still granted, now by a different position or template, so the row's source moved.</summary>
    Repointed,
}

public sealed record PositionRoleChange(
    Guid TenantId,
    Guid UserId,
    Guid RoleId,
    Guid? PositionId,
    PositionRoleChangeKind Kind);

/// <param name="AssignedBy">Recorded on added rows. <see cref="Guid.Empty"/> for a system backfill.</param>
/// <param name="Apply">False only reports what would change.</param>
/// <param name="AllowGrants">False only removes and repoints: used when the caller may not hand out
/// a role that needs approval.</param>
public sealed record PositionRoleSyncOptions(Guid AssignedBy, bool Apply = true, bool AllowGrants = true);

/// <summary>
/// Keeps the user_roles rows that come from positions (SourcePositionId set) in step with the
/// positions people hold. A position's access template role used to be copied only at onboarding,
/// so a later change to the position's role, or a move to another position, never reached the
/// user. The reconcile is idempotent and only touches position-sourced rows: a role assigned
/// directly is never removed or taken over. It does not save; the caller saves, so the change
/// lands in the caller's transaction and SaveChanges evicts the users' cached sessions.
/// </summary>
public interface IPositionRoleSync
{
    Task<IReadOnlyList<PositionRoleChange>> ReconcileUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, PositionRoleSyncOptions options, CancellationToken ct = default);

    /// <summary>Reconciles every active holder of the position. Run it after the position's access
    /// template has been saved: the grants are read from the database.</summary>
    Task<IReadOnlyList<PositionRoleChange>> ReconcilePositionHoldersAsync(
        Guid tenantId, Guid positionId, PositionRoleSyncOptions options, CancellationToken ct = default);
}
