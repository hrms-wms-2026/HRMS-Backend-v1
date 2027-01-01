using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;

public interface IPlatformAuthEventRepository
{
    Task<IReadOnlyList<PlatformAuthEvent>> ListByUserIdAsync(Guid userId, CancellationToken ct = default);
    Task<IReadOnlyList<PlatformAuthEvent>> ListAllAsync(CancellationToken ct = default);

    /// <summary>One page of events, newest first, with the number of rows that match the filter.</summary>
    Task<(IReadOnlyList<PlatformAuthEvent> Items, int Total)> ListAsync(
        PlatformAuthEventFilter filter,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task AddAsync(PlatformAuthEvent authEvent, CancellationToken ct = default);
}

/// <param name="Search">Part of the user's name or e-mail, the IP address or the user agent; or a whole user id.</param>
public sealed record PlatformAuthEventFilter(
    string? EventType = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null);
