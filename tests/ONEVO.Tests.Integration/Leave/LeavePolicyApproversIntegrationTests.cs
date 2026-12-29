using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Approval;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Policy;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Request;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>Several approvers per time off policy, on SQL Server with the tenant policy on.</summary>
public sealed class LeavePolicyApproversIntegrationTests
{
    private static (Guid VersionId, Guid LeaveTypeId) AddPolicy(MyTeamDb helper, ApplicationDbContext db, string mode, params Guid?[] steps)
    {
        var leaveTypeId = helper.AddLeaveType(db);
        var policy = new LeavePolicy { Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveTypeId = leaveTypeId, Name = $"Policy {Guid.NewGuid():N}" };
        var version = new LeavePolicyVersion
        {
            Id = Guid.NewGuid(), TenantId = helper.TenantId, LeavePolicyId = policy.Id, VersionNumber = 1, EffectiveFrom = new DateOnly(2027, 1, 1),
            AmountHours = 8m, AmountPeriod = LeaveAmountPeriods.Month, EligibleFrom = LeaveEligibility.Immediately, MinRequestHours = 1m, ApprovalMode = mode,
        };
        db.AddRange(policy, version);
        db.AddRange(steps.Select((id, i) => new LeavePolicyVersionApprover
        {
            Id = Guid.NewGuid(), TenantId = helper.TenantId, LeavePolicyVersionId = version.Id, SequenceOrder = i + 1, EmployeeId = id,
            Kind = id is null ? LeavePolicyApproverKinds.Usual : LeavePolicyApproverKinds.Person,
        }));
        return (version.Id, leaveTypeId);
    }

    private static LeaveRequestApprover Row(MyTeamDb helper, Guid requestId, Guid employeeId, int order, string status) => new()
    {
        Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveRequestId = requestId, ApproverEmployeeId = employeeId, SequenceOrder = order,
        Status = status, DecidedAt = status == LeaveRequestApproverStatuses.Pending ? null : new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero),
    };

    private static EfLeaveApprovalRepository Approvals(ApplicationDbContext db) => new(db, null!); // every request here has its policy version, so nothing is resolved

    [Fact]
    public async Task Steps_are_read_in_order_hidden_from_other_tenants_and_removed_with_their_version()
    {
        var helper = await MyTeamDb.CreateAsync();
        var other = await helper.AddTenantAsync();
        Guid versionId, maya;
        await using (var db = helper.NewContext())
        {
            maya = helper.AddEmployee(db).Id;
            (versionId, _) = AddPolicy(helper, db, LeaveApprovalModes.InOrder, null, maya);
            await db.SaveChangesAsync();
        }

        await using (var foreign = helper.NewTenantContext(other.TenantId))
            (await new EfLeavePolicyRepository(foreign).ListApproversAsync(helper.TenantId, [versionId])).Should().BeEmpty();

        await using (var db = helper.NewTenantContext())
        {
            var repository = new EfLeavePolicyRepository(db);
            (await repository.ListApproversAsync(helper.TenantId, [versionId])).Select(a => a.EmployeeId).Should().Equal(null, maya);
            repository.RemoveVersion(await db.LeavePolicyVersions.SingleAsync(v => v.Id == versionId));
            await repository.SaveChangesAsync();
            (await repository.ListApproversAsync(helper.TenantId, [versionId])).Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Two_approvers_deciding_at_the_same_moment_cannot_both_leave_the_request_pending()
    {
        var helper = await MyTeamDb.CreateAsync();
        Guid requestId;
        await using (var db = helper.NewContext())
        {
            var (versionId, leaveTypeId) = AddPolicy(helper, db, LeaveApprovalModes.AllMustApprove);
            var request = helper.AddApprovedLeave(db, helper.AddEmployee(db).Id, leaveTypeId, new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 7));
            request.Status = LeaveRequestStatuses.Pending;
            request.LeavePolicyVersionId = versionId;
            requestId = request.Id;
            db.AddRange(Enumerable.Range(1, 2).Select(i => Row(helper, requestId, helper.AddEmployee(db).Id, i, LeaveRequestApproverStatuses.Pending)));
            await db.SaveChangesAsync();
        }

        await using var firstDb = helper.NewTenantContext();
        await using var secondDb = helper.NewTenantContext();
        var first = (await Approvals(firstDb).GetStateAsync(helper.TenantId, requestId))!;
        var second = (await Approvals(secondDb).GetStateAsync(helper.TenantId, requestId))!;
        // What LeaveApprovalDecisionService does for an approval that is not the last one.
        first.Approvers[0].Status = LeaveRequestApproverStatuses.Approved;
        first.Request.UpdatedAt = DateTimeOffset.UtcNow;
        second.Approvers[1].Status = LeaveRequestApproverStatuses.Approved;
        second.Request.UpdatedAt = DateTimeOffset.UtcNow;

        await Approvals(firstDb).SaveChangesAsync();
        // ExceptionHandlerMiddleware answers this one with 409 "changed by someone else".
        await Approvals(secondDb).Invoking(r => r.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
    }

    [Theory]
    [InlineData(LeaveApprovalModes.AnyOne, 1)] // one approval is enough, so there is no "0 of 2" to show
    [InlineData(LeaveApprovalModes.AllMustApprove, 2)]
    public async Task Progress_counts_the_approvals_a_request_needs(string mode, int expected)
    {
        var helper = await MyTeamDb.CreateAsync();
        Guid requesterId;
        await using (var db = helper.NewContext())
        {
            var (versionId, leaveTypeId) = AddPolicy(helper, db, mode);
            requesterId = helper.AddEmployee(db).Id;
            var request = helper.AddApprovedLeave(db, requesterId, leaveTypeId, new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 7));
            request.Status = LeaveRequestStatuses.Pending;
            request.LeavePolicyVersionId = versionId;
            db.AddRange(Enumerable.Range(1, 2).Select(i => Row(helper, request.Id, helper.AddEmployee(db).Id, i, LeaveRequestApproverStatuses.Pending)));
            await db.SaveChangesAsync();
        }

        await using var tenantDb = helper.NewTenantContext();
        var row = (await new EfLeaveRequestRepository(tenantDb, null!).ListOwnAsync(
            helper.TenantId, requesterId, new LeaveRequestListFilter(null, null, null, null))).Should().ContainSingle().Subject;

        (row.ApprovedApproverCount, row.ApproverCount).Should().Be((0, expected));
    }

    [Theory]
    [InlineData(LeaveApprovalModes.AnyOne, true)]
    [InlineData(LeaveApprovalModes.AllMustApprove, true)]
    [InlineData(LeaveApprovalModes.InOrder, false)] // rejected before it was their turn: they never heard of it
    public async Task History_keeps_a_settled_request_for_the_approvers_who_were_asked(string mode, bool expected)
    {
        var helper = await MyTeamDb.CreateAsync();
        Guid settledId, openId, asked;
        await using (var db = helper.NewContext())
        {
            var (versionId, leaveTypeId) = AddPolicy(helper, db, mode);
            asked = helper.AddEmployee(db).Id;
            LeaveRequest Request(string status, string mine)
            {
                var request = helper.AddApprovedLeave(db, helper.AddEmployee(db).Id, leaveTypeId, new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 7));
                request.Status = status;
                request.LeavePolicyVersionId = versionId;
                db.AddRange(Row(helper, request.Id, helper.AddEmployee(db).Id, 1, status), Row(helper, request.Id, asked, 2, mine));
                return request;
            }
            settledId = Request(LeaveRequestStatuses.Rejected, LeaveRequestApproverStatuses.Skipped).Id;
            openId = Request(LeaveRequestStatuses.Pending, LeaveRequestApproverStatuses.Pending).Id;
            await db.SaveChangesAsync();
        }

        await using var tenantDb = helper.NewTenantContext();
        var history = await Approvals(tenantDb).ListApprovalHistoryAsync(helper.TenantId, asked, null, null, 50);

        history.Any(h => h.Request.Id == settledId && h.SettledByOthers).Should().Be(expected);
        history.Should().NotContain(h => h.Request.Id == openId);
    }
}
