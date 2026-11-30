using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Lookups;

namespace ONEVO.Infrastructure.Persistence.Repositories.Auth;

public sealed class EfTenantOwnerLookup(ApplicationDbContext db, IDateTimeProvider clock) : ITenantOwnerLookup
{
    // Provisioned tenants seed "Owner" (DefaultRoleSeeder); dev smoke tenants seed "Tenant Owner"
    // (same names as EfUserAccountRepository and OfficeProjectReconciler).
    private static readonly string[] OwnerRoleNames = ["Owner", "Tenant Owner"];

    /// <summary>The earliest current owner who is also an active employee (a checklist task can only be
    /// turned into a Work task for an active employee), else the earliest current owner.</summary>
    public async Task<Guid?> GetOwnerUserIdAsync(Guid tenantId, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var ownerUserIds = await db.UserRoles.AsNoTracking()
            .Where(ur => ur.TenantId == tenantId
                && ur.Role.IsSystem && OwnerRoleNames.Contains(ur.Role.Name)
                && (ur.ExpiresAt == null || ur.ExpiresAt > now))
            .OrderBy(ur => ur.AssignedAt).ThenBy(ur => ur.UserId)
            .Select(ur => ur.UserId)
            .ToListAsync(ct);
        if (ownerUserIds.Count == 0)
            return null;

        var activeEmployeeUserIds = await db.Employees.AsNoTracking()
            .Where(e => e.TenantId == tenantId
                && ownerUserIds.Contains(e.UserId)
                && e.EmploymentStatusId == EmploymentStatusIds.Active)
            .Select(e => e.UserId)
            .ToListAsync(ct);

        var employedOwners = ownerUserIds.Where(activeEmployeeUserIds.Contains).ToList();
        return employedOwners.Count > 0 ? employedOwners[0] : ownerUserIds[0];
    }
}
