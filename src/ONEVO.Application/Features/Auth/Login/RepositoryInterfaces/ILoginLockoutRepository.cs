namespace ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;

/// <summary>
/// Counts wrong passwords per tenant user and locks the account for a while (SEC-06). The count is in the
/// database, so it survives a restart and is shared by all instances. Callers must be in the user's tenant
/// context, and must answer a locked account exactly like a wrong password.
/// </summary>
public interface ILoginLockoutRepository
{
    /// <summary>
    /// Counts one wrong password; the fifth in a row locks the account. Attempts during a lock do not
    /// extend it, and an expired lock starts a new count.
    /// </summary>
    Task RegisterFailureAsync(Guid userId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Call after the password was proven correct. False when the account is locked: the sign-in must
    /// fail. Otherwise forgets earlier wrong passwords.
    /// </summary>
    Task<bool> TryPassAsync(Guid userId, DateTimeOffset now, CancellationToken ct = default);
}
