using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Mappers;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Queries.ListSignInEvents;

public sealed class ListSignInEventsQueryHandler
    : IRequestHandler<ListSignInEventsQuery, Result<SignInEventListResponse>>
{
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;

    private readonly IPlatformAuthEventRepository _authEvents;
    private readonly IPlatformUserRepository _users;

    public ListSignInEventsQueryHandler(IPlatformAuthEventRepository authEvents, IPlatformUserRepository users)
    {
        _authEvents = authEvents;
        _users = users;
    }

    public Task<Result<SignInEventListResponse>> Handle(ListSignInEventsQuery request, CancellationToken ct)
        => ReadAsync(_authEvents, _users, request, MaxPageSize, ct);

    /// <summary>Also used by the export, which reads one large page.</summary>
    internal static async Task<Result<SignInEventListResponse>> ReadAsync(
        IPlatformAuthEventRepository authEvents,
        IPlatformUserRepository users,
        ListSignInEventsQuery request,
        int maxPageSize,
        CancellationToken ct)
    {
        if (request.From is { } from && request.To is { } to && from > to)
            return Result<SignInEventListResponse>.Failure("'from' must be on or before 'to'.");

        var search = Blank(request.Search);
        if (search?.Length > MaxSearchLength)
            return Result<SignInEventListResponse>.Failure($"'search' can have at most {MaxSearchLength} characters.");

        var pageSize = Math.Clamp(request.PageSize, 1, maxPageSize);
        // The upper bound keeps the row offset inside an int.
        var page = Math.Clamp(request.Page, 1, int.MaxValue / pageSize);

        var filter = new PlatformAuthEventFilter(Blank(request.EventType), search, request.From, request.To);
        var (items, total) = await authEvents.ListAsync(filter, page, pageSize, ct);

        var usersById = (await users.ListUsersAsync(ct)).ToDictionary(u => u.Id);
        var rows = items
            .Select(e => PlatformAccessMapper.Map(e, e.UserId is Guid id ? usersById.GetValueOrDefault(id) : null))
            .ToList();

        return Result<SignInEventListResponse>.Success(new SignInEventListResponse(rows, total, page, pageSize));
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
