using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Policy.Commands.Common;
using ONEVO.Application.Features.Leave.Policy.Commands.CreateLeavePolicy;
using ONEVO.Application.Features.Leave.Policy.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Leave.Policy.Services;

/// <summary>The one place a leave policy (plus version 1 and its assignments) is created, for an
/// explicit tenant. Used by the tenant create command and by the platform's time-off configuration
/// template.</summary>
public sealed class LeavePolicyCreationService
{
    private readonly ILeavePolicyRepository _policies;
    private readonly IDateTimeProvider _clock;
    private readonly LeavePolicyAssignmentService _assignments;
    private readonly ILeaveApproverDirectory _approvers;

    public LeavePolicyCreationService(
        ILeavePolicyRepository policies, IDateTimeProvider clock, LeavePolicyAssignmentService assignments,
        ILeaveApproverDirectory approvers)
    {
        _policies = policies;
        _clock = clock;
        _assignments = assignments;
        _approvers = approvers;
    }

    /// <summary>The request must already have passed <see cref="CreateLeavePolicyCommandValidator"/>.
    /// <paramref name="actorId"/> is the tenant user doing it, or null for a platform action.</summary>
    public async Task<Result<LeavePolicyWriteResult>> CreateAsync(
        Guid tenantId, Guid? actorId, CreateLeavePolicyCommand request, CancellationToken ct)
    {
        var leaveType = await _policies.GetLeaveTypeAsync(tenantId, request.LeaveTypeId, ct);
        if (leaveType is null || !leaveType.IsActive)
            return Result<LeavePolicyWriteResult>.NotFound("The selected time off type no longer exists.");

        var name = request.Name.Trim();
        if (await _policies.ExistsByNameAsync(tenantId, name, excludingPolicyId: null, ct))
            return Result<LeavePolicyWriteResult>.Conflict("A time off policy with this name already exists.");

        var missing = await _policies.ListMissingTargetsAsync(tenantId, request.Assignments, ct);
        if (missing.Count > 0)
            return Result<LeavePolicyWriteResult>.Failure("Some of the selected company, departments or positions no longer exist.");

        if (!await LeavePolicyNamedApprovers.AreEligibleAsync(_approvers, tenantId, request.Rules, ct))
            return Result<LeavePolicyWriteResult>.Failure(LeavePolicyNamedApprovers.NotEligible);

        var policy = new LeavePolicy
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            LeaveTypeId = leaveType.Id,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            IsActive = true,
            CreatedAt = _clock.UtcNow,
        };

        var plan = await _assignments.PlanPolicyTargetsAsync(tenantId, policy.Id, policy.LeaveTypeId, request.Assignments, ct);
        if (plan.Conflicts.Count > 0 && !request.ReplaceConflicts)
            return Result<LeavePolicyWriteResult>.Success(LeavePolicyWriteResult.NeedsConfirmation(plan.Conflicts));

        var version = LeavePolicyVersionFactory.Create(
            tenantId, policy.Id, 1, _clock.Today, request.Rules, actorId, _clock.UtcNow);

        await _assignments.ApplyAsync(tenantId, policy, plan, actorId, ct, beforeSave: () =>
        {
            _policies.AddPolicy(policy);
            _policies.AddVersion(version);
        });

        return Result<LeavePolicyWriteResult>.Success(LeavePolicyWriteResult.Written(policy.Id));
    }
}
