using FluentAssertions;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Request;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>Runs the Leave approvals report's read on SQL Server, so its joins translate, and checks the submitted-date,
/// employee and tenant cuts, the policy version's approval mode and the approver rows in order.</summary>
public sealed class LeaveApprovalsReportReadIntegrationTests
{
    private static readonly DateTimeOffset From = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = new(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Reads_requests_submitted_in_the_window_with_mode_and_approvers()
    {
        var helper = await MyTeamDb.CreateAsync();
        Guid ann, inOrder, noPolicy;
        Guid first, second;
        await using (var db = helper.NewContext())
        {
            var annEmployee = helper.AddEmployee(db);
            ann = annEmployee.Id;
            var outsider = helper.AddEmployee(db).Id;
            first = helper.AddEmployee(db, lastName: "First").Id;
            second = helper.AddEmployee(db, lastName: "Second").Id;
            var type = helper.AddLeaveType(db);
            var policy = new LeavePolicy { Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveTypeId = type, Name = "Annual policy" };
            var version = new LeavePolicyVersion
            {
                Id = Guid.NewGuid(), TenantId = helper.TenantId, LeavePolicyId = policy.Id, VersionNumber = 1,
                EffectiveFrom = new DateOnly(2026, 1, 1), AmountHours = 80m, ApprovalMode = LeaveApprovalModes.InOrder,
            };
            db.LeavePolicies.Add(policy);
            db.LeavePolicyVersions.Add(version);

            LeaveRequest Request(Guid employee, DateTimeOffset created)
            {
                var request = helper.AddApprovedLeave(db, employee, type, new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 21));
                request.Status = LeaveRequestStatuses.Pending;
                request.ApprovedAt = null;
                request.CreatedAt = created;
                return request;
            }

            var ordered = Request(ann, new DateTimeOffset(2026, 12, 5, 6, 0, 0, TimeSpan.Zero));
            ordered.LeavePolicyVersionId = version.Id;
            inOrder = ordered.Id;
            noPolicy = Request(ann, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)).Id;      // first instant counts
            Request(ann, new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));                    // end is exclusive
            Request(ann, new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero));                    // before the window
            Request(outsider, new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));                // not asked for
            await db.SaveChangesAsync();

            db.LeaveRequestApprovers.AddRange(
                new LeaveRequestApprover
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveRequestId = inOrder, ApproverEmployeeId = second,
                    SequenceOrder = 2, Status = LeaveRequestApproverStatuses.Pending,
                },
                new LeaveRequestApprover
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveRequestId = inOrder, ApproverEmployeeId = first,
                    SequenceOrder = 1, Status = LeaveRequestApproverStatuses.Approved,
                    DecidedAt = new DateTimeOffset(2026, 12, 6, 6, 0, 0, TimeSpan.Zero), Comment = "Fine by me",
                });
            await db.SaveChangesAsync();
        }

        await using var read = helper.NewContext();
        var rows = await new EfLeaveRequestReadRepository(read).ListApprovalsForReportAsync(helper.TenantId, [ann], From, To);

        rows.Select(r => r.Request.Id).Should().BeEquivalentTo([inOrder, noPolicy]);
        var ordered1 = rows.Single(r => r.Request.Id == inOrder);
        ordered1.ApprovalMode.Should().Be(LeaveApprovalModes.InOrder);
        ordered1.LeaveTypeName.Should().Be("Annual");
        ordered1.Approvers.Select(a => a.ApproverEmployeeId).Should().Equal(first, second);
        ordered1.Approvers[0].Comment.Should().Be("Fine by me");
        var bare = rows.Single(r => r.Request.Id == noPolicy);
        bare.ApprovalMode.Should().BeNull();
        bare.Approvers.Should().BeEmpty();
    }
}
