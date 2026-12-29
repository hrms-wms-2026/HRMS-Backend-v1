using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Cancellation.Commands;
using ONEVO.Application.Common.Models;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Entitlement.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Cancellation;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>Giving back one day of approved time off that was worked, on SQL Server: exact balance, history rows, undo
/// and two reviewers at once. The request runs 30 Dec - 1 Jan, so it is charged to the year it starts in. Requires Docker.</summary>
public sealed class ReturnWorkedTimeOffIntegrationTests
{
    private static readonly DateOnly Dec30 = new(2025, 12, 30), Dec31 = new(2025, 12, 31), Jan1 = new(2026, 1, 1);

    private sealed record Seed(MyTeamDb Db, Guid EmployeeId, Guid RequestId, Guid ReviewerUserId, Guid EntitlementId);

    private static async Task<Seed> SeedAsync()
    {
        var helper = await MyTeamDb.CreateAsync();
        await using var db = helper.NewContext();
        var employee = helper.AddEmployee(db);
        var reviewer = helper.AddEmployee(db, lastName: "Reviewer");
        var type = helper.AddLeaveType(db);
        var request = helper.AddApprovedLeave(db, employee.Id, type, Dec30, Jan1);
        (request.TotalHours, request.PaidHours, request.UnpaidHours) = (24m, 16m, 8m);
        // 1 Jan ran past the balance, so it is unpaid.
        foreach (var (date, paid) in new[] { (Dec30, 8m), (Dec31, 8m), (Jan1, 0m) })
            db.LeaveRequestDayAllocations.Add(new LeaveRequestDayAllocation
            {
                Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveRequestId = request.Id, LeaveDate = date,
                HoursUnit = 8m, PaidHoursUnit = paid, UnpaidHoursUnit = 8m - paid,
            });
        LeaveEntitlement Balance(int year, decimal used) => new()
        {
            Id = Guid.NewGuid(), TenantId = helper.TenantId, EmployeeId = employee.Id, LeaveTypeId = type, Year = year,
            TotalHours = 80m, UsedHours = used, Source = LeaveEntitlementSources.Auto,
        };
        var charged = Balance(2025, 16m);
        db.LeaveEntitlements.AddRange(charged, Balance(2026, 0m));
        await db.SaveChangesAsync();
        return new Seed(helper, employee.Id, request.Id, reviewer.UserId, charged.Id);
    }

    private static ReturnWorkedTimeOffCommandHandler Handler(Seed seed, ApplicationDbContext db, bool canApprove = true)
    {
        return new ReturnWorkedTimeOffCommandHandler(
            new Reviewer(seed.Db.TenantId, seed.ReviewerUserId, canApprove), new ONEVO.Infrastructure.Persistence.Repositories.EfEmployeeRepository(db),
            new EfLeaveCancellationRepository(db), new SystemDateTimeProvider());
    }

    private sealed class Reviewer(Guid tenantId, Guid userId, bool canApprove) : ICurrentUser
    {
        public Guid UserId => userId;
        public Guid TenantId => tenantId;
        public string Email => "reviewer@my-team-test.onevo.dev";
        public IReadOnlyList<string> Permissions => canApprove ? ["leave:approve"] : [];
        public bool HasPermission(string permission) => Permissions.Contains(permission);
        public bool IsAuthenticated => true;
    }

    private static async Task<(decimal Used2025, decimal Used2026, string Status, List<decimal> History)> ReadAsync(Seed seed)
    {
        await using var db = seed.Db.NewTenantContext();
        var balances = await db.LeaveEntitlements.AsNoTracking().ToDictionaryAsync(e => e.Year, e => e.UsedHours);
        var status = (await db.LeaveRequests.AsNoTracking().SingleAsync(r => r.Id == seed.RequestId)).Status;
        var history = await db.LeaveBalanceAudits.AsNoTracking().Where(a => a.RelatedRequestId == seed.RequestId)
            .OrderByDescending(a => a.HoursChanged).Select(a => a.HoursChanged).ToListAsync();
        return (balances[2025], balances[2026], status, history);
    }

    private static async Task<Result<IReadOnlyList<ReturnedTimeOffDay>>> GiveBackAsync(Seed seed, DateOnly day, bool canApprove = true)
    {
        await using var db = seed.Db.NewTenantContext();
        return await Handler(seed, db, canApprove).Handle(new ReturnWorkedTimeOffCommand(seed.EmployeeId, day, [seed.RequestId]), default);
    }

    [Fact]
    public async Task OnlyTheWorkedDayComesBack_Once_AndUndoTakesItAgain()
    {
        var seed = await SeedAsync();

        Assert.Equal(403, (await GiveBackAsync(seed, Dec31, canApprove: false)).StatusCode);
        var given = await GiveBackAsync(seed, Dec31);
        Assert.True(given.IsSuccess, given.Error);
        Assert.Equal(8m, Assert.Single(given.Value!).PaidHours);
        var after = await ReadAsync(seed);
        Assert.Equal((8m, 0m, LeaveRequestStatuses.Approved), (after.Used2025, after.Used2026, after.Status));
        Assert.Equal([8m], after.History);

        Assert.Equal(409, (await GiveBackAsync(seed, Dec31)).StatusCode);
        Assert.Equal(8m, (await ReadAsync(seed)).Used2025);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var db = seed.Db.NewTenantContext();
            var undone = await Handler(seed, db).Handle(new UndoReturnWorkedTimeOffCommand(
                seed.EmployeeId, Dec31, given.Value!.Select(d => new TimeOffDayKey(d.LeaveRequestId, d.AllocationId)).ToList()), default);
            Assert.Equal(attempt == 0, undone.IsSuccess);
        }
        var restored = await ReadAsync(seed);
        Assert.Equal((16m, 0m), (restored.Used2025, restored.Used2026));
        Assert.Equal([8m, -8m], restored.History);
    }

    [Fact]
    public async Task AnUnpaidDayIsReleasedWithoutTouchingTheBalance()
    {
        var seed = await SeedAsync();

        Assert.True((await GiveBackAsync(seed, Jan1)).IsSuccess);

        var after = await ReadAsync(seed);
        Assert.Equal((16m, 0m), (after.Used2025, after.Used2026));
        Assert.Empty(after.History);
    }

    [Fact]
    public async Task TwoReviewersAtOnce_GiveTheDayBackOnce()
    {
        var seed = await SeedAsync();
        await using var slow = seed.Db.NewTenantContext();
        // The second reviewer has already read the request when the first one decides.
        await slow.LeaveRequests.SingleAsync(r => r.Id == seed.RequestId);
        await slow.LeaveEntitlements.ToListAsync();
        await slow.LeaveRequestDayAllocations.ToListAsync();

        Assert.True((await GiveBackAsync(seed, Dec30)).IsSuccess);
        var second = await Handler(seed, slow).Handle(new ReturnWorkedTimeOffCommand(seed.EmployeeId, Dec30, [seed.RequestId]), default);

        Assert.Equal(409, second.StatusCode);
        var after = await ReadAsync(seed);
        Assert.Equal(8m, after.Used2025);
        Assert.Equal([8m], after.History);
    }
}
