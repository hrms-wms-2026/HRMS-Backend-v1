using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Domain.Features.Auth.Entities;

namespace ONEVO.Application.Features.Auth.Permission.Services;

public sealed class PositionRoleSync : IPositionRoleSync
{
    private readonly IPositionRoleSyncRepository _repository;
    private readonly IDateTimeProvider _clock;

    public PositionRoleSync(IPositionRoleSyncRepository repository, IDateTimeProvider clock)
    {
        _repository = repository;
        _clock = clock;
    }

    public async Task<IReadOnlyList<PositionRoleChange>> ReconcilePositionHoldersAsync(
        Guid tenantId, Guid positionId, PositionRoleSyncOptions options, CancellationToken ct = default)
    {
        var holderUserIds = await _repository.ListHolderUserIdsAsync(tenantId, positionId, ct);
        return await ReconcileUsersAsync(tenantId, holderUserIds, options, ct);
    }

    public async Task<IReadOnlyList<PositionRoleChange>> ReconcileUsersAsync(
        Guid tenantId, IReadOnlyCollection<Guid> userIds, PositionRoleSyncOptions options, CancellationToken ct = default)
    {
        var ids = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
            return [];

        var grants = await _repository.ListGrantsForUsersAsync(tenantId, ids, ct);
        var planned = await _repository.ListPlannedPositionsForUsersAsync(tenantId, ids, ct);
        var rows = await _repository.ListUserRolesTrackedAsync(tenantId, ids, ct);
        var now = _clock.UtcNow;
        var changes = new List<PositionRoleChange>();

        foreach (var userId in ids)
        {
            // One row per (user, role): when two positions grant the same role, the lowest position
            // id is the source, so repeated runs pick the same one.
            var desired = grants
                .Where(g => g.UserId == userId)
                .GroupBy(g => g.RoleId)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.PositionId).First());
            var userRows = rows.Where(r => r.UserId == userId).ToList();
            // Onboarding grants the role when the wizard finishes, but the seat stays planned until
            // the invitation is accepted. A row whose position the user has a planned seat in is
            // kept; it is never granted from a planned seat (a pending position change must not
            // hand out the new role before approval).
            var plannedPositionIds = planned.Where(p => p.UserId == userId).Select(p => p.PositionId).ToHashSet();

            foreach (var row in userRows.Where(r => r.SourcePositionId is not null))
            {
                if (!desired.TryGetValue(row.RoleId, out var grant))
                {
                    if (plannedPositionIds.Contains(row.SourcePositionId!.Value))
                        continue;

                    changes.Add(new PositionRoleChange(tenantId, userId, row.RoleId, row.SourcePositionId, PositionRoleChangeKind.Removed));
                    if (options.Apply)
                        _repository.Remove(row);
                    continue;
                }

                if (row.SourcePositionId != grant.PositionId || row.SourcePositionAccessTemplateId != grant.AccessTemplateId)
                {
                    changes.Add(new PositionRoleChange(tenantId, userId, row.RoleId, grant.PositionId, PositionRoleChangeKind.Repointed));
                    if (options.Apply)
                    {
                        row.SourcePositionId = grant.PositionId;
                        row.SourcePositionAccessTemplateId = grant.AccessTemplateId;
                    }
                }
            }

            if (!options.AllowGrants)
                continue;

            // user_roles is keyed on (user, role): a role the user already has, directly or from a
            // position, is left as it is.
            foreach (var grant in desired.Values.Where(g => userRows.All(r => r.RoleId != g.RoleId)))
            {
                changes.Add(new PositionRoleChange(tenantId, userId, grant.RoleId, grant.PositionId, PositionRoleChangeKind.Added));
                if (!options.Apply)
                    continue;

                await _repository.AddAsync(new UserRole
                {
                    TenantId = tenantId,
                    UserId = userId,
                    RoleId = grant.RoleId,
                    AssignedAt = now,
                    AssignedBy = options.AssignedBy,
                    SourcePositionId = grant.PositionId,
                    SourcePositionAccessTemplateId = grant.AccessTemplateId,
                }, ct);
            }
        }

        return changes;
    }
}
