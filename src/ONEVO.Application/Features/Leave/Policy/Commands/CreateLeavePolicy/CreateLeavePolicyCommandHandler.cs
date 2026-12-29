using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Entitlement.Services;
using ONEVO.Application.Features.Leave.Policy.Commands.Common;
using ONEVO.Application.Features.Leave.Policy.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Request.Services;

namespace ONEVO.Application.Features.Leave.Policy.Commands.CreateLeavePolicy;

public sealed class CreateLeavePolicyCommandHandler : IRequestHandler<CreateLeavePolicyCommand, Result<LeavePolicyWriteResult>>
{
    private readonly ICurrentUser _currentUser;
    private readonly LeavePolicyCreationService _creation;
    private readonly LeaveCreditRefresher? _credits;

    public CreateLeavePolicyCommandHandler(
        ILeavePolicyRepository policies, ICurrentUser currentUser, IDateTimeProvider clock, LeavePolicyAssignmentService assignments,
        ILeaveApproverDirectory approvers, LeaveCreditRefresher? credits = null)
    {
        _currentUser = currentUser;
        _creation = new LeavePolicyCreationService(policies, clock, assignments, approvers);
        _credits = credits;
    }

    public async Task<Result<LeavePolicyWriteResult>> Handle(CreateLeavePolicyCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeavePolicyWriteResult>.Forbidden("Authentication required.");

        var result = await _creation.CreateAsync(_currentUser.TenantId, _currentUser.UserId, request, ct);
        if (result.IsSuccess && result.Value?.PolicyId is not null && _credits is not null)
            await _credits.RefreshAsync(_currentUser.TenantId, null, _currentUser.UserId, ct);
        return result;
    }
}
