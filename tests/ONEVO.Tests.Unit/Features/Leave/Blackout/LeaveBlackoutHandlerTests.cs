using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Blackout.Commands.CreateLeaveBlackout;
using ONEVO.Application.Features.Leave.Blackout.Commands.DeactivateLeaveBlackout;
using ONEVO.Application.Features.Leave.Blackout.Commands.UpdateLeaveBlackout;
using ONEVO.Application.Features.Leave.Blackout.Queries.GetLeaveBlackoutCalendar;
using ONEVO.Application.Features.Leave.Blackout.Queries.GetLeaveBlackoutImpact;
using ONEVO.Application.Features.Leave.Blackout.Queries.ListLeaveBlackouts;
using ONEVO.Application.Features.Leave.Blackout.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Blackout.Entities;
using ONEVO.Domain.Features.Leave.Common;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Blackout;

public class LeaveBlackoutHandlerTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<ILeaveBlackoutRepository> _repo = new();
    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    public LeaveBlackoutHandlerTests()
    {
        _user.SetupGet(x => x.IsAuthenticated).Returns(true);
        _user.SetupGet(x => x.TenantId).Returns(_tenantId);
        _user.SetupGet(x => x.UserId).Returns(_userId);
        _clock.SetupGet(x => x.UtcNow).Returns(Now);
        _clock.SetupGet(x => x.Today).Returns(DateOnly.FromDateTime(Now.UtcDateTime));
    }

    private LeaveBlackoutPeriod Blackout(string name, DateOnly start, DateOnly end, bool active = true) => new()
    {
        Id = Guid.NewGuid(), TenantId = _tenantId, Name = name, StartDate = start, EndDate = end, IsActive = active
    };

    // ---- validation ----

    [Fact]
    public void Validator_RejectsEndBeforeStart_BlankName_LongReason_AndDuplicateIds()
    {
        var validator = new CreateLeaveBlackoutCommandValidator();
        var id = Guid.NewGuid();

        var result = validator.Validate(new CreateLeaveBlackoutCommand(
            " ", new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 24), new string('x', 201), [id, id], null, [Guid.Empty]));

        result.Errors.Select(e => e.ErrorMessage).Should().Contain(new[]
        {
            "Name is required.",
            "End date must be on or after the start date.",
            "Reason cannot exceed 200 characters.",
            "Legal entities must be distinct, non-empty ids (at most 100).",
            "Time off types must be distinct, non-empty ids (at most 100)."
        });
    }

    [Fact]
    public void Validator_AcceptsAOneDayBlackoutWithNoScope()
    {
        var day = new DateOnly(2026, 12, 24);
        new UpdateLeaveBlackoutCommandValidator()
            .Validate(new UpdateLeaveBlackoutCommand(Guid.NewGuid(), "Audit day", day, day, null, null, null, null))
            .IsValid.Should().BeTrue();
    }

    // ---- commands ----

    [Fact]
    public async Task Create_SavesUnderTheCurrentTenant_WithTrimmedTextAndEmptyListsForAll()
    {
        LeaveBlackoutPeriod? saved = null;
        _repo.Setup(r => r.AddAsync(It.IsAny<LeaveBlackoutPeriod>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveBlackoutPeriod, CancellationToken>((b, _) => saved = b)
            .Returns(Task.CompletedTask);
        var department = Guid.NewGuid();

        var result = await new CreateLeaveBlackoutCommandHandler(_repo.Object, _user.Object, _clock.Object).Handle(
            new CreateLeaveBlackoutCommand("  Year-end closing ", new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 31), "  ", null, [department], null),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        saved!.TenantId.Should().Be(_tenantId);
        saved.Name.Should().Be("Year-end closing");
        saved.Reason.Should().BeNull();
        saved.IsActive.Should().BeTrue();
        saved.LegalEntityIds.Should().BeEmpty();
        saved.DepartmentIds.Should().Equal(department);
        saved.LeaveTypeIds.Should().BeEmpty();
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_WhenNotAuthenticated_IsForbidden()
    {
        _user.SetupGet(x => x.IsAuthenticated).Returns(false);

        var result = await new CreateLeaveBlackoutCommandHandler(_repo.Object, _user.Object, _clock.Object).Handle(
            new CreateLeaveBlackoutCommand("X", new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 24), null, null, null, null),
            CancellationToken.None);

        result.StatusCode.Should().Be(403);
        _repo.Verify(r => r.AddAsync(It.IsAny<LeaveBlackoutPeriod>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_ABlackoutOfAnotherTenant_IsNotFound()
    {
        // The repository only looks in the current tenant; a foreign id is simply not there.
        var foreignId = Guid.NewGuid();
        _repo.Setup(r => r.GetByIdAsync(_tenantId, foreignId, It.IsAny<CancellationToken>())).ReturnsAsync((LeaveBlackoutPeriod?)null);

        var result = await new UpdateLeaveBlackoutCommandHandler(_repo.Object, _user.Object, _clock.Object).Handle(
            new UpdateLeaveBlackoutCommand(foreignId, "X", new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 24), null, null, null, null),
            CancellationToken.None);

        result.StatusCode.Should().Be(404);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_ChangesDatesAndScope()
    {
        var blackout = Blackout("Audit", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5));
        _repo.Setup(r => r.GetByIdAsync(_tenantId, blackout.Id, It.IsAny<CancellationToken>())).ReturnsAsync(blackout);
        var leaveType = Guid.NewGuid();

        var result = await new UpdateLeaveBlackoutCommandHandler(_repo.Object, _user.Object, _clock.Object).Handle(
            new UpdateLeaveBlackoutCommand(blackout.Id, "Audit week", new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 11), "External audit", null, null, [leaveType]),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        blackout.Name.Should().Be("Audit week");
        blackout.StartDate.Should().Be(new DateOnly(2026, 12, 7));
        blackout.LeaveTypeIds.Should().Equal(leaveType);
        blackout.UpdatedAt.Should().Be(Now);
    }

    [Fact]
    public async Task Deactivate_SetsInactive_AndUnknownIdIsNotFound()
    {
        var blackout = Blackout("Audit", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 5));
        _repo.Setup(r => r.GetByIdAsync(_tenantId, blackout.Id, It.IsAny<CancellationToken>())).ReturnsAsync(blackout);
        var handler = new DeactivateLeaveBlackoutCommandHandler(_repo.Object, _user.Object, _clock.Object);

        (await handler.Handle(new DeactivateLeaveBlackoutCommand(blackout.Id), CancellationToken.None)).IsSuccess.Should().BeTrue();
        blackout.IsActive.Should().BeFalse();
        (await handler.Handle(new DeactivateLeaveBlackoutCommand(Guid.NewGuid()), CancellationToken.None)).StatusCode.Should().Be(404);
    }

    // ---- list ----

    [Fact]
    public async Task List_SelfServiceCallersOnlySeeActive_EvenWhenAskingForAll()
    {
        _user.Setup(x => x.HasPermission(PermissionCatalog.Leave.Manage)).Returns(false);
        var active = Blackout("Active", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2));
        _repo.Setup(r => r.ListAsync(_tenantId, false, It.IsAny<CancellationToken>())).ReturnsAsync([active]);

        var result = await new ListLeaveBlackoutsQueryHandler(_repo.Object, _user.Object, _clock.Object)
            .Handle(new ListLeaveBlackoutsQuery("all"), CancellationToken.None);

        result.Value!.Select(b => b.Name).Should().Equal("Active");
        _repo.Verify(r => r.ListAsync(_tenantId, true, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task List_ManagersCanFilterInactive_AndUpcomingDropsEndedOnes()
    {
        _user.Setup(x => x.HasPermission(PermissionCatalog.Leave.Manage)).Returns(true);
        var ended = Blackout("Ended", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2));
        var upcoming = Blackout("Upcoming", new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 31));
        var inactive = Blackout("Off", new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 31), active: false);
        _repo.Setup(r => r.ListAsync(_tenantId, true, It.IsAny<CancellationToken>())).ReturnsAsync([ended, upcoming, inactive]);
        var handler = new ListLeaveBlackoutsQueryHandler(_repo.Object, _user.Object, _clock.Object);

        (await handler.Handle(new ListLeaveBlackoutsQuery("inactive"), CancellationToken.None)).Value!.Select(b => b.Name).Should().Equal("Off");
        (await handler.Handle(new ListLeaveBlackoutsQuery("all", UpcomingOnly: true), CancellationToken.None)).Value!
            .Select(b => b.Name).Should().Equal("Upcoming", "Off");
        (await handler.Handle(new ListLeaveBlackoutsQuery("bogus"), CancellationToken.None)).IsSuccess.Should().BeFalse();
    }

    // ---- impact (DEC-131) ----

    [Fact]
    public async Task Impact_CountsApprovedAndPendingInScope_AndIgnoresRejectedCancelledAndOutOfScope()
    {
        var engineering = Guid.NewGuid();
        var sales = Guid.NewGuid();
        var leaveType = Guid.NewGuid();
        LeaveBlackoutImpactRow Row(string status, Guid department) => new(
            Guid.NewGuid(), Guid.NewGuid(), "Someone", Guid.NewGuid(), department, leaveType, "Annual",
            new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero), status);
        _repo.Setup(r => r.ListOverlappingRequestsAsync(_tenantId, new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 31), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                Row(LeaveRequestStatuses.Approved, engineering),
                Row(LeaveRequestStatuses.Approved, engineering),
                Row(LeaveRequestStatuses.Pending, engineering),
                Row(LeaveRequestStatuses.Rejected, engineering),
                Row(LeaveRequestStatuses.Cancelled, engineering),
                Row(LeaveRequestStatuses.Pending, sales)
            ]);

        var result = await new GetLeaveBlackoutImpactQueryHandler(_repo.Object, _user.Object).Handle(
            new GetLeaveBlackoutImpactQuery(new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 31), null, [engineering], null),
            CancellationToken.None);

        result.Value!.ApprovedCount.Should().Be(2);
        result.Value.PendingCount.Should().Be(1);
        result.Value.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task Impact_RejectsAnInvertedRange()
    {
        var result = await new GetLeaveBlackoutImpactQueryHandler(_repo.Object, _user.Object).Handle(
            new GetLeaveBlackoutImpactQuery(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 24), null, null, null),
            CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
    }

    // ---- calendar ----

    [Fact]
    public async Task Calendar_ReturnsOnlyBlackoutsForTheEmployeesLegalEntityAndDepartment()
    {
        var legalEntity = Guid.NewGuid();
        var department = Guid.NewGuid();
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(x => x.GetByUserIdAsync(_tenantId, _userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = Guid.NewGuid(), TenantId = _tenantId, LegalEntityId = legalEntity, DepartmentId = department });
        var everyone = Blackout("Year-end", new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 31));
        var mine = Blackout("Dept audit", new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 11));
        mine.DepartmentIds = [department];
        var other = Blackout("Other entity", new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 15));
        other.LegalEntityIds = [Guid.NewGuid()];
        _repo.Setup(r => r.ListActiveOverlappingAsync(_tenantId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), It.IsAny<CancellationToken>()))
            .ReturnsAsync([everyone, mine, other]);

        var result = await new GetLeaveBlackoutCalendarQueryHandler(_repo.Object, employees.Object, _user.Object).Handle(
            new GetLeaveBlackoutCalendarQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), CancellationToken.None);

        result.Value!.Select(b => b.Name).Should().Equal("Dept audit", "Year-end");
    }

    [Fact]
    public async Task Calendar_WithoutAnEmployeeRecord_IsEmpty()
    {
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(x => x.GetByUserIdAsync(_tenantId, _userId, It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);

        var result = await new GetLeaveBlackoutCalendarQueryHandler(_repo.Object, employees.Object, _user.Object).Handle(
            new GetLeaveBlackoutCalendarQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)), CancellationToken.None);

        result.Value.Should().BeEmpty();
        _repo.Verify(r => r.ListActiveOverlappingAsync(It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
