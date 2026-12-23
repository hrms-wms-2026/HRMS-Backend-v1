using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;

/// <summary>Every call is scoped by an explicit tenant id in addition to the EF tenant filter and RLS.</summary>
public interface IUserNotificationPreferenceRepository
{
    Task<UserNotificationPreference?> GetAsync(Guid tenantId, Guid userId, CancellationToken ct = default);
    Task<UserNotificationPreference?> GetTrackedAsync(Guid tenantId, Guid userId, CancellationToken ct = default);
    Task AddAsync(UserNotificationPreference preference, CancellationToken ct = default);
}
