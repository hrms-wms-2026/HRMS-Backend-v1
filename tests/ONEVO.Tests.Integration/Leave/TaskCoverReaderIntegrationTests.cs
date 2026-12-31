using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Covering;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>When a cover person may work on someone else's task, on SQL Server with the tenant policy on.
/// The owner is away 5 to 7 January 2027.</summary>
public sealed class TaskCoverReaderIntegrationTests
{
    private static readonly DateOnly From = new(2027, 1, 5), To = new(2027, 1, 7);

    private sealed class Clock(DateOnly day) : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = new(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
        public DateOnly Today => day;
    }

    private sealed record Seed(MyTeamDb Helper, Guid Owner, Guid Cover, Guid TaskId, Guid OtherTaskId, Guid RequestId, Guid LeaveTypeId, Guid CoverId)
    {
        public async Task<bool> CoversAsync(DateOnly day, Guid? taskId = null, Guid? connectAs = null)
        {
            await using var db = Helper.NewTenantContext(connectAs);
            return await new EfTaskCoverReader(db, new Clock(day)).IsCoveringAsync(Helper.TenantId, taskId ?? TaskId, Cover);
        }

        public async Task ChangeAsync(Func<ApplicationDbContext, Task> change)
        {
            await using var db = Helper.NewContext();
            await change(db);
            await db.SaveChangesAsync();
        }
    }

    private static async Task<Seed> SeedAsync(string status = LeaveTaskCoverStatuses.Accepted)
    {
        var helper = await MyTeamDb.CreateAsync();
        await using var db = helper.NewContext();
        var owner = helper.AddEmployee(db).Id;
        var cover = helper.AddEmployee(db).Id;
        var (projectId, root) = helper.AddProject(db, owner);
        var open = helper.AddStatus(db, projectId, marksComplete: false);
        var covered = helper.AddTask(db, projectId, root, open, 0, new DateOnly(2027, 1, 6), assigneeEmployeeId: owner).Id;
        var other = helper.AddTask(db, projectId, root, open, 0, new DateOnly(2027, 1, 6), assigneeEmployeeId: owner).Id;
        var leaveType = helper.AddLeaveType(db);
        var request = helper.AddApprovedLeave(db, owner, leaveType, From, To).Id;
        var coverId = Guid.NewGuid();
        await db.SaveChangesAsync();
        db.LeaveTaskCovers.Add(new LeaveTaskCover
        {
            Id = coverId, TenantId = helper.TenantId, LeaveRequestId = request, CoverEmployeeId = cover, Status = status, FromDate = From, ToDate = To,
        });
        db.LeaveTaskCoverTasks.Add(new LeaveTaskCoverTask { Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveTaskCoverId = coverId, TaskId = covered });
        await db.SaveChangesAsync();
        return new Seed(helper, owner, cover, covered, other, request, leaveType, coverId);
    }

    [Fact]
    public async Task Covers_only_the_picked_task_and_only_on_the_days_away()
    {
        var seed = await SeedAsync();

        (await seed.CoversAsync(From)).Should().BeTrue();
        (await seed.CoversAsync(To)).Should().BeTrue();
        (await seed.CoversAsync(From.AddDays(-1))).Should().BeFalse("the time off has not started");
        (await seed.CoversAsync(To.AddDays(1))).Should().BeFalse("the time off is over");
        (await seed.CoversAsync(From, seed.OtherTaskId)).Should().BeFalse("nobody asked them to cover that one");

        await using var db = seed.Helper.NewTenantContext();
        (await new EfTaskCoverReader(db, new Clock(From)).ListCoveredTaskIdsAsync(seed.Helper.TenantId, seed.Cover))
            .Should().Equal(seed.TaskId);
        (await new EfTaskCoverReader(db, new Clock(From)).ListCoveredTaskIdsAsync(seed.Helper.TenantId, seed.Owner)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(LeaveTaskCoverStatuses.Pending)]
    [InlineData(LeaveTaskCoverStatuses.Declined)]
    [InlineData(LeaveTaskCoverStatuses.Closed)]
    public async Task Nothing_opens_up_unless_they_accepted(string status)
        => (await (await SeedAsync(status)).CoversAsync(From)).Should().BeFalse();

    [Theory]
    [InlineData(LeaveRequestStatuses.Pending)]
    [InlineData(LeaveRequestStatuses.Rejected)]
    [InlineData(LeaveRequestStatuses.Cancelled)]
    public async Task Ends_at_once_when_the_time_off_is_not_approved(string status)
    {
        var seed = await SeedAsync();
        await seed.ChangeAsync(async db => (await db.LeaveRequests.SingleAsync(r => r.Id == seed.RequestId)).Status = status);
        (await seed.CoversAsync(From)).Should().BeFalse();
    }

    [Fact]
    public async Task Stops_the_day_the_owner_is_back_when_the_time_off_is_cut_short()
    {
        var seed = await SeedAsync();
        await seed.ChangeAsync(async db =>
        {
            var request = await db.LeaveRequests.SingleAsync(r => r.Id == seed.RequestId);
            request.Status = LeaveRequestStatuses.Cancelled;
            request.PartialCancelEffectiveDate = From.AddDays(1);
        });
        (await seed.CoversAsync(From)).Should().BeTrue();
        (await seed.CoversAsync(From.AddDays(1))).Should().BeFalse();
    }

    [Fact]
    public async Task Ends_when_the_task_goes_to_someone_else()
    {
        var seed = await SeedAsync();
        await seed.ChangeAsync(async db =>
            db.TaskAssignments.Remove(await db.TaskAssignments.SingleAsync(a => a.TaskId == seed.TaskId)));
        (await seed.CoversAsync(From)).Should().BeFalse();
    }

    [Fact]
    public async Task Only_the_days_the_cover_person_is_away_too_are_lost()
    {
        var seed = await SeedAsync();
        await seed.ChangeAsync(db =>
        {
            seed.Helper.AddApprovedLeave(db, seed.Cover, seed.LeaveTypeId, From.AddDays(1), From.AddDays(1));
            return Task.CompletedTask;
        });
        (await seed.CoversAsync(From)).Should().BeTrue();
        (await seed.CoversAsync(From.AddDays(1))).Should().BeFalse();
        (await seed.CoversAsync(To)).Should().BeTrue();
    }

    [Fact]
    public async Task Another_tenant_never_sees_it()
    {
        var seed = await SeedAsync();
        var other = await seed.Helper.AddTenantAsync();
        (await seed.CoversAsync(From, connectAs: other.TenantId)).Should().BeFalse();
    }
}
