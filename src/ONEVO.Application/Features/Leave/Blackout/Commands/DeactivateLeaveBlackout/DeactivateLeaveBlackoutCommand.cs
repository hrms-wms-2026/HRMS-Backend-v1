using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;

namespace ONEVO.Application.Features.Leave.Blackout.Commands.DeactivateLeaveBlackout;

public record DeactivateLeaveBlackoutCommand(Guid Id) : IRequest<Result>;

/// <summary>An inactive blackout stops warning immediately, also on requests already pending.</summary>
public sealed class DeactivateLeaveBlackoutCommandHandler : IRequestHandler<DeactivateLeaveBlackoutCommand, Result>
{
    private readonly ILeaveBlackoutRepository _blackouts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public DeactivateLeaveBlackoutCommandHandler(ILeaveBlackoutRepository blackouts, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _blackouts = blackouts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result> Handle(DeactivateLeaveBlackoutCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");

        var entity = await _blackouts.GetByIdAsync(_currentUser.TenantId, request.Id, ct);
        if (entity is null)
            return Result.NotFound("Blackout period not found.");

        if (entity.IsActive)
        {
            entity.IsActive = false;
            entity.UpdatedAt = _clock.UtcNow;
            await _blackouts.SaveChangesAsync(ct);
        }
        return Result.Success();
    }
}
