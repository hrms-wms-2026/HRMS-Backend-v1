using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Infrastructure.Persistence.Repositories.Auth;

public sealed class EfTenantOwnerLookup(ApplicationDbContext db, IDateTimeProvider clock) : ITenantOwnerLookup
{
    // Provisioned tenants seed "Owner" (DefaultRoleSeeder); dev smoke tenants seed "Tenant Owner"
    // (same names as EfUserAccountRepository and OfficeProjectReconciler).
    private static readonly string[] OwnerRoleNames = ["Owner", "Tenant Owner"];

    public async Task<Guid?> GetOwnerUserIdAsync(Guid tenantId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var ownerUserIds = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.TenantId == tenantId
                && ur.Role.IsSystem && OwnerRoleNames.Contains(ur.Role.Name)
                && (ur.ExpiresAt == null || ur.ExpiresAt > now))
            .OrderBy(ur => ur.AssignedAt).ThenBy(ur => ur.UserId)
            .Select(ur => ur.UserId)
            .Take(1)
            .ToListAsync(ct);
        return ownerUserIds.Count == 0 ? null : ownerUserIds[0];
    }
}
