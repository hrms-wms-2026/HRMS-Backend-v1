using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;
using ONEVO.Application.Features.Leave.Blackout.Mappers;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Validation;

namespace ONEVO.Application.Features.Leave.Blackout.Commands.UpdateLeaveBlackout;

public record UpdateLeaveBlackoutCommand(
    Guid Id,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    IReadOnlyList<Guid>? LegalEntityIds,
    IReadOnlyList<Guid>? DepartmentIds,
    IReadOnlyList<Guid>? LeaveTypeIds) : IRequest<Result<LeaveBlackoutResponse>>, ILeaveBlackoutInput;

public sealed class UpdateLeaveBlackoutCommandValidator : LeaveBlackoutInputValidator<UpdateLeaveBlackoutCommand>;

/// <summary>Changing the dates never touches leave already approved (DEC-131): the warning is recomputed whenever a
/// pending request is opened.</summary>
public sealed class UpdateLeaveBlackoutCommandHandler : IRequestHandler<UpdateLeaveBlackoutCommand, Result<LeaveBlackoutResponse>>
{
    private readonly ILeaveBlackoutRepository _blackouts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public UpdateLeaveBlackoutCommandHandler(ILeaveBlackoutRepository blackouts, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _blackouts = blackouts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<LeaveBlackoutResponse>> Handle(UpdateLeaveBlackoutCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeaveBlackoutResponse>.Forbidden("Authentication required.");

        var entity = await _blackouts.GetByIdAsync(_currentUser.TenantId, request.Id, ct);
        if (entity is null)
            return Result<LeaveBlackoutResponse>.NotFound("Blackout period not found.");

        LeaveBlackoutInputApplier.Apply(entity, request);
        entity.UpdatedAt = _clock.UtcNow;
        await _blackouts.SaveChangesAsync(ct);
        return Result<LeaveBlackoutResponse>.Success(LeaveBlackoutMapper.ToResponse(entity));
    }
}
