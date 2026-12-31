using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;

namespace ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;

/// <summary>Single UPDATE statements, so parallel wrong passwords are all counted.</summary>
public sealed class EfLoginLockoutRepository(ApplicationDbContext db) : ILoginLockoutRepository
{
    // The same rule as the admin console sign-in (AdminLoginCommandHandler).
    private const int Threshold = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    public async Task RegisterFailureAsync(Guid userId, DateTimeOffset now, CancellationToken ct = default)
    {
        var lockedUntil = now.Add(LockDuration);

        // Every expression reads the row as it was before this update. A lock that is still in the row
        // here has expired, so this failure is the first of a new count.
        await db.Users
            .Where(u => u.Id == userId && (u.LockedUntil == null || u.LockedUntil <= now))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(u => u.FailedLoginCount, u => u.LockedUntil == null ? u.FailedLoginCount + 1 : 1)
                    .SetProperty(
                        u => u.LockedUntil,
                        u => u.LockedUntil == null && u.FailedLoginCount + 1 >= Threshold
                            ? (DateTimeOffset?)lockedUntil
                            : null),
                ct);
    }

    public async Task<bool> TryPassAsync(Guid userId, DateTimeOffset now, CancellationToken ct = default)
    {
        if (await db.Users.AnyAsync(u => u.Id == userId && u.LockedUntil > now, ct))
            return false;

        await db.Users
            .Where(u => u.Id == userId
                && (u.FailedLoginCount > 0 || u.LockedUntil != null)
                && (u.LockedUntil == null || u.LockedUntil <= now))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(u => u.FailedLoginCount, 0)
                    .SetProperty(u => u.LockedUntil, (DateTimeOffset?)null),
                ct);
        return true;
    }
}
