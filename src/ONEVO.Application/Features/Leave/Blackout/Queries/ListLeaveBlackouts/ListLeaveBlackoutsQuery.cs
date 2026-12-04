using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;
using ONEVO.Application.Features.Leave.Blackout.Mappers;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;

namespace ONEVO.Application.Features.Leave.Blackout.Queries.ListLeaveBlackouts;

public static class LeaveBlackoutStatusFilters
{
    public const string Active = "active";
    public const string Inactive = "inactive";
    public const string All = "all";
}

/// <param name="Status">active (default), inactive or all. Only leave:manage holders see inactive ones.</param>
/// <param name="UpcomingOnly">Only blackouts that have not ended yet.</param>
public record ListLeaveBlackoutsQuery(string? Status = null, bool UpcomingOnly = false)
    : IRequest<Result<IReadOnlyList<LeaveBlackoutResponse>>>;

public sealed class ListLeaveBlackoutsQueryHandler
    : IRequestHandler<ListLeaveBlackoutsQuery, Result<IReadOnlyList<LeaveBlackoutResponse>>>
{
    private readonly ILeaveBlackoutRepository _blackouts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public ListLeaveBlackoutsQueryHandler(ILeaveBlackoutRepository blackouts, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _blackouts = blackouts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<IReadOnlyList<LeaveBlackoutResponse>>> Handle(ListLeaveBlackoutsQuery request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<IReadOnlyList<LeaveBlackoutResponse>>.Forbidden("Authentication required.");

        var status = (request.Status ?? LeaveBlackoutStatusFilters.Active).Trim().ToLowerInvariant();
        if (status is not (LeaveBlackoutStatusFilters.Active or LeaveBlackoutStatusFilters.Inactive or LeaveBlackoutStatusFilters.All))
            return Result<IReadOnlyList<LeaveBlackoutResponse>>.Failure("Status must be active, inactive or all.");
        if (status != LeaveBlackoutStatusFilters.Active && !_currentUser.HasPermission(PermissionCatalog.Leave.Manage))
            status = LeaveBlackoutStatusFilters.Active;

        var rows = await _blackouts.ListAsync(_currentUser.TenantId, includeInactive: status != LeaveBlackoutStatusFilters.Active, ct);
        var today = _clock.Today;
        var filtered = rows
            .Where(b => status switch
            {
                LeaveBlackoutStatusFilters.Inactive => !b.IsActive,
                LeaveBlackoutStatusFilters.Active => b.IsActive,
                _ => true
            })
            .Where(b => !request.UpcomingOnly || b.EndDate >= today)
            .Select(LeaveBlackoutMapper.ToResponse)
            .ToList();
        return Result<IReadOnlyList<LeaveBlackoutResponse>>.Success(filtered);
    }
}
