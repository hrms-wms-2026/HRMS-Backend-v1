using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Policy.Commands.Common;
using ONEVO.Application.Features.Leave.Policy.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Policy.Services;

namespace ONEVO.Application.Features.Leave.Policy.Commands.CreateLeavePolicy;

public sealed class CreateLeavePolicyCommandHandler : IRequestHandler<CreateLeavePolicyCommand, Result<LeavePolicyWriteResult>>
{
    private readonly ICurrentUser _currentUser;
    private readonly LeavePolicyCreationService _creation;

    public CreateLeavePolicyCommandHandler(
        ILeavePolicyRepository policies, ICurrentUser currentUser, IDateTimeProvider clock, LeavePolicyAssignmentService assignments)
    {
        _currentUser = currentUser;
        _creation = new LeavePolicyCreationService(policies, clock, assignments);
    }

    public async Task<Result<LeavePolicyWriteResult>> Handle(CreateLeavePolicyCommand request, CancellationToken ct)
    {
        if (!_currentUser.IsAuthenticated)
            return Result<LeavePolicyWriteResult>.Forbidden("Authentication required.");

        return await _creation.CreateAsync(_currentUser.TenantId, _currentUser.UserId, request, ct);
    }
}
