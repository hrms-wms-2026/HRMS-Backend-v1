using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.DTOs.Responses;
using ONEVO.Application.Features.Leave.Blackout.Mappers;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Validation;
using ONEVO.Domain.Features.Leave.Blackout.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Leave.Blackout.Commands.CreateLeaveBlackout;

public record CreateLeaveBlackoutCommand(
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    IReadOnlyList<Guid>? LegalEntityIds,
    IReadOnlyList<Guid>? DepartmentIds,
    IReadOnlyList<Guid>? LeaveTypeIds) : IRequest<Result<LeaveBlackoutResponse>>, ILeaveBlackoutInput;

public sealed class CreateLeaveBlackoutCommandValidator : LeaveBlackoutInputValidator<CreateLeaveBlackoutCommand>;

public sealed class CreateLeaveBlackoutCommandHandler : IRequestHandler<CreateLeaveBlackoutCommand, Result<LeaveBlackoutResponse>>
{
    private readonly ILeaveBlackoutRepository _blackouts;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public CreateLeaveBlackoutCommandHandler(ILeaveBlackoutRepository blackouts, ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _blackouts = blackouts;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<LeaveBlackoutResponse>> Handle(CreateLeaveBlackoutCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeaveBlackoutResponse>.Forbidden("Authentication required.");
        if (_currentUser.TenantId == Guid.Empty)
            return Result<LeaveBlackoutResponse>.Forbidden("Tenant context missing.");

        var entity = new LeaveBlackoutPeriod
        {
            Id = SequentialGuid.NewId(),
            TenantId = _currentUser.TenantId,
            CreatedAt = _clock.UtcNow,
            IsActive = true
        };
        LeaveBlackoutInputApplier.Apply(entity, request);

        await _blackouts.AddAsync(entity, ct);
        await _blackouts.SaveChangesAsync(ct);
        return Result<LeaveBlackoutResponse>.Success(LeaveBlackoutMapper.ToResponse(entity));
    }
}
