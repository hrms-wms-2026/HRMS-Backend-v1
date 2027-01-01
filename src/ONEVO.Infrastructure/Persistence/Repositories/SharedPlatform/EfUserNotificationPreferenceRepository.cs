using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Persistence.Repositories.SharedPlatform;

public sealed class EfUserNotificationPreferenceRepository(ApplicationDbContext db) : IUserNotificationPreferenceRepository
{
    public Task<UserNotificationPreference?> GetAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
        => db.UserNotificationPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == tenantId && p.UserId == userId, ct);

    public Task<UserNotificationPreference?> GetTrackedAsync(Guid tenantId, Guid userId, CancellationToken ct = default)
        => db.UserNotificationPreferences.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.UserId == userId, ct);

    public async Task AddAsync(UserNotificationPreference preference, CancellationToken ct = default)
        => await db.UserNotificationPreferences.AddAsync(preference, ct);
}
