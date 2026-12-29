using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Approval.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Catalog;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Tests.Unit.Fakes;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Informing;

/// <summary>Who is away (employee list hover) and telling colleagues about it, for a company at +05:30.</summary>
public class TimeOffInformingTests
{
    private static readonly TimeSpan Colombo = new(5, 30, 0);

    /// <summary>A company-local time in January 2027.</summary>
    private static DateTimeOffset Jan(int day, int hour, int minute = 0) => new DateTimeOffset(2027, 1, day, hour, minute, 0, Colombo).ToUniversalTime();

    private sealed class Fixture
    {
        public Guid TenantId { get; } = Guid.NewGuid();
        public LegalEntity Company { get; }
        public Employee Away { get; }
        public Employee Approver { get; }
        public Employee Manager { get; }
        public Employee Teammate { get; }
        public Employee InDepartment { get; }
        public Employee Left { get; }
        public LeaveRequest Request { get; }
        public List<LeaveRequestApprover> Approvers { get; } = [];
        public List<LeaveRequestInformedPerson> Told { get; } = [];
        public List<(Guid UserId, string Template, IReadOnlyDictionary<string, string> Values, string? Entity)> Sent { get; } = [];
        public FakeDateTimeProvider Clock { get; } = new() { UtcNow = Jan(1, 9) };
        public Mock<ICurrentUser> User { get; } = new();
        public Mock<IEmployeeRepository> Employees { get; } = new();
        public Mock<ILeaveInformedPeopleRepository> Informed { get; } = new();
        public Mock<ILeaveRequestReadRepository> Requests { get; } = new();
        public Mock<ILegalEntityRepository> Companies { get; } = new();
        public Guid DepartmentId { get; } = Guid.NewGuid();

        public Fixture()
        {
            Company = new LegalEntity { Id = Guid.NewGuid(), TenantId = TenantId, Name = "Acme", Timezone = "Asia/Colombo", CountryCode = "LKA", CurrencyCode = "LKR" };
            Away = Person("Arjun"); Approver = Person("Dana"); Manager = Person("Maya"); Teammate = Person("Priya");
            InDepartment = Person("Sam"); Left = Person("Lee"); Left.EmploymentStatusId = EmploymentStatusIds.Resigned;
            var all = new[] { Away, Approver, Manager, Teammate, InDepartment, Left };
            Request = new LeaveRequest
            {
                Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = Away.Id, LeaveTypeId = Guid.NewGuid(), Status = LeaveRequestStatuses.Approved,
                StartAt = Jan(5, 9), EndAt = Jan(7, 18), Reason = "Surgery",
            };
            Approvers.Add(new LeaveRequestApprover { Id = Guid.NewGuid(), LeaveRequestId = Request.Id, ApproverEmployeeId = Approver.Id, Status = LeaveRequestApproverStatuses.Approved });

            User.SetupGet(x => x.TenantId).Returns(TenantId);
            Act(Approver, "leave:approve");
            Employees.Setup(x => x.GetByUserIdAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, Guid id, CancellationToken _) => all.FirstOrDefault(e => e.UserId == id));
            Employees.Setup(x => x.ListByIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) => all.Where(e => ids.Contains(e.Id)).ToDictionary(e => e.Id));
            Employees.Setup(x => x.ListAncestorChainEmployeeIdsAsync(TenantId, Away.Id, It.IsAny<CancellationToken>())).ReturnsAsync([Manager.Id]);
            Employees.Setup(x => x.ListDirectReportEmployeeIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([Away.Id, Teammate.Id, Approver.Id, Left.Id]);
            Employees.Setup(x => x.ListByDepartmentIdsAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([Away, Teammate, InDepartment, Left]);
            Companies.Setup(x => x.GetByIdForTenantAsync(TenantId, Company.Id, It.IsAny<CancellationToken>())).ReturnsAsync(Company);
            Informed.Setup(x => x.ListAsync(TenantId, Request.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => Told.ToList());
            Informed.Setup(x => x.AddAsync(It.IsAny<IReadOnlyCollection<LeaveRequestInformedPerson>>(), It.IsAny<CancellationToken>()))
                .Callback((IReadOnlyCollection<LeaveRequestInformedPerson> people, CancellationToken _) => Told.AddRange(people)).Returns(Task.CompletedTask);
        }

        private Employee Person(string name) => new()
        {
            Id = Guid.NewGuid(), TenantId = TenantId, UserId = Guid.NewGuid(), FirstName = name, LastName = "", LegalEntityId = Company.Id,
            DepartmentId = DepartmentId, EmploymentStatusId = EmploymentStatusIds.Active,
        };

        public void Act(Employee who, params string[] permissions)
        {
            User.SetupGet(x => x.UserId).Returns(who.UserId);
            User.Setup(x => x.HasPermission(It.IsAny<string>())).Returns((string p) => permissions.Contains(p));
        }

        public TimeOffInformNotifier Notifier()
        {
            var schedules = new Mock<IEmployeeWorkScheduleProvider>();
            schedules.Setup(x => x.LoadAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(EmployeeWorkScheduleLookup.Empty);
            var notifications = new Mock<INotificationDispatcher>();
            notifications.Setup(x => x.SendTemplatedAsync(TenantId, It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(),
                    It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
                .Callback((Guid _, Guid user, string template, IReadOnlyDictionary<string, string> values, string? entity, Guid? _, CancellationToken _) =>
                    Sent.Add((user, template, values, entity)))
                .Returns(Task.CompletedTask);
            return new TimeOffInformNotifier(Informed.Object, Employees.Object, new TimeOffPeriodReader(Companies.Object, schedules.Object, Clock),
                notifications.Object, User.Object, Clock);
        }

        public InformOthersAboutTimeOffHandler Handler()
        {
            var approvals = new Mock<ILeaveApprovalRepository>();
            approvals.Setup(x => x.GetStateAsync(TenantId, Request.Id, It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new LeaveApprovalState(Request, null, Away, "Sick leave", "SL", LeaveApprovalModes.AnyOne, Approvers));
            return new InformOthersAboutTimeOffHandler(User.Object, Employees.Object, approvals.Object, Informed.Object, Notifier(), Clock);
        }

        public Task Tell(TimeOffChange change) => Notifier().TellAboutChangeAsync(Request, Away, change, default);

        public CurrentTimeOffReader Reader(LeaveRequest? approved = null, LeaveRequest? partly = null)
        {
            Requests.Setup(x => x.ListApprovedCoveringAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(approved is null ? [] : [approved]);
            Requests.Setup(x => x.ListPartiallyCancelledCoveringAsync(TenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(partly is null ? [] : [partly]);
            return new CurrentTimeOffReader(Requests.Object, Companies.Object);
        }
    }

    // ---- telling people ---------------------------------------------------------------------------

    [Fact]
    public async Task The_message_says_who_and_when_and_never_why()
    {
        var f = new Fixture();

        var result = await f.Handler().Handle(new InformOthersAboutTimeOffCommand(f.Request.Id, [f.Manager.Id], "Ask Priya meanwhile"), default);

        result.IsSuccess.Should().BeTrue(result.Error);
        var sent = f.Sent.Should().ContainSingle().Subject;
        sent.UserId.Should().Be(f.Manager.UserId);
        sent.Values["message"].Should().Be("Arjun will be away 5–7 Jan. Note from Dana: Ask Priya meanwhile");
        string.Join(" ", sent.Values.Values).Should().NotContainAny("Sick", "Surgery");
        sent.Entity.Should().BeNull("the people told cannot open the request");
    }

    [Theory]
    [InlineData("time_off_informed")]
    [InlineData("time_off_informed_changed")]
    public void The_templates_offer_no_field_for_the_kind_of_time_off(string template)
        => NotificationEventCatalog.All.Single(e => e.Key == template).AllowedVariables.Select(v => v.Key).Should().BeEquivalentTo("employeeName", "message");

    [Fact]
    public async Task Only_people_who_need_to_hear_it_are_told_and_only_once()
    {
        var f = new Fixture();
        var everyone = new[] { f.Away.Id, f.Approver.Id, f.Manager.Id, f.Manager.Id, f.Left.Id };

        (await f.Handler().Handle(new InformOthersAboutTimeOffCommand(f.Request.Id, everyone, null), default)).Value!.ToldCount.Should().Be(1);
        var again = await f.Handler().Handle(new InformOthersAboutTimeOffCommand(f.Request.Id, everyone, null), default);

        again.StatusCode.Should().Be(422);
        f.Sent.Select(s => s.UserId).Should().Equal(f.Manager.UserId);
        f.Told.Should().ContainSingle(t => t.EmployeeId == f.Manager.Id && t.InformedByEmployeeId == f.Approver.Id);
    }

    [Fact]
    public async Task The_popup_offers_the_manager_team_and_department_without_people_who_know_or_left()
    {
        var f = new Fixture();
        f.Told.Add(new LeaveRequestInformedPerson { EmployeeId = f.InDepartment.Id, InformedAt = Jan(1, 8) });

        var options = (await f.Handler().Handle(new GetTimeOffInformOptionsQuery(f.Request.Id), default)).Value!;

        options.Message.Should().Be("Arjun will be away 5–7 Jan.");
        options.Manager!.Name.Should().Be("Maya");
        options.Team.Select(p => p.Name).Should().Equal("Priya");
        options.Department.Select(p => p.Name).Should().Equal("Priya");
        options.AlreadyTold.Select(p => p.Name).Should().Equal("Sam");
    }

    [Theory]
    [InlineData(LeaveRequestStatuses.Pending)]
    [InlineData(LeaveRequestStatuses.Rejected)]
    [InlineData(LeaveRequestStatuses.Cancelled)]
    public async Task Nobody_can_be_told_unless_the_time_off_is_approved(string status)
    {
        var f = new Fixture();
        f.Request.Status = status;

        (await f.Handler().Handle(new InformOthersAboutTimeOffCommand(f.Request.Id, [f.Manager.Id], null), default)).StatusCode.Should().Be(409);
        f.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Nobody_can_be_told_once_it_is_over()
    {
        var f = new Fixture();
        f.Clock.UtcNow = Jan(7, 18);

        (await f.Handler().Handle(new InformOthersAboutTimeOffCommand(f.Request.Id, [f.Manager.Id], null), default)).StatusCode.Should().Be(409);
    }

    [Fact]
    public async Task Only_an_approver_of_the_request_or_someone_who_manages_time_off_may_tell_others()
    {
        var f = new Fixture();
        async Task<int?> Try(Employee who, params string[] permissions)
        {
            f.Act(who, permissions);
            return (await f.Handler().Handle(new GetTimeOffInformOptionsQuery(f.Request.Id), default)).StatusCode;
        }

        (await Try(f.Away)).Should().Be(403);
        (await Try(f.Teammate, "leave:approve")).Should().Be(403, "they approve other people's time off, not this one");
        (await Try(f.Approver)).Should().Be(403, "the permission was taken away since");
        f.Act(f.Teammate, "leave:manage");
        (await f.Handler().Handle(new GetTimeOffInformOptionsQuery(f.Request.Id), default)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Two_people_telling_the_same_person_at_once_is_a_clear_conflict()
    {
        var f = new Fixture();
        f.Informed.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new UniqueConstraintConflictException(new Exception("duplicate")));

        var result = await f.Handler().Handle(new InformOthersAboutTimeOffCommand(f.Request.Id, [f.Manager.Id], null), default);

        (result.StatusCode, result.Error).Should().Be((409, InformOthersAboutTimeOffHandler.JustTold));
    }

    // ---- changes ------------------------------------------------------------------------------------

    [Theory]
    [InlineData(TimeOffChange.Cancelled, "Arjun will not be away 5–7 Jan after all.")]
    [InlineData(TimeOffChange.Unconfirmed, "Arjun's time off 5–7 Jan is not confirmed any more. You will be told if it is approved again.")]
    [InlineData(TimeOffChange.Confirmed, "Arjun will be away 5–7 Jan.")]
    public async Task The_same_people_hear_about_a_change(TimeOffChange change, string message)
    {
        var f = new Fixture();
        f.Told.Add(new LeaveRequestInformedPerson { EmployeeId = f.Manager.Id });
        f.Told.Add(new LeaveRequestInformedPerson { EmployeeId = f.Left.Id });
        f.Told.Add(new LeaveRequestInformedPerson { EmployeeId = f.Approver.Id });

        await f.Tell(change);

        var sent = f.Sent.Should().ContainSingle("people who left and whoever made the change are skipped").Subject;
        (sent.UserId, sent.Template, sent.Values["message"]).Should().Be((f.Manager.UserId, TimeOffInformNotifier.ChangedTemplate, message));
    }

    [Fact]
    public async Task Cancelling_the_rest_names_the_new_last_day()
    {
        var f = new Fixture();
        f.Told.Add(new LeaveRequestInformedPerson { EmployeeId = f.Manager.Id });
        f.Clock.UtcNow = Jan(5, 12);
        f.Request.Status = LeaveRequestStatuses.Cancelled;
        f.Request.PartialCancelEffectiveDate = new DateOnly(2027, 1, 7);

        await f.Tell(TimeOffChange.Shortened);

        f.Sent.Single().Values["message"].Should().Be("Arjun is now away only until 6 Jan.");
    }

    [Fact]
    public async Task Nothing_is_sent_when_nobody_was_told_or_it_is_over()
    {
        var f = new Fixture();
        await f.Tell(TimeOffChange.Cancelled);
        f.Told.Add(new LeaveRequestInformedPerson { EmployeeId = f.Manager.Id });
        f.Clock.UtcNow = Jan(8, 9);
        await f.Tell(TimeOffChange.Cancelled);

        f.Sent.Should().BeEmpty();
    }

    // ---- dates --------------------------------------------------------------------------------------

    public static TheoryData<DateTimeOffset, DateTimeOffset, string> Periods => new()
    {
        { Jan(5, 0), Jan(6, 0), "on 5 Jan" },                                    // ends at midnight: one day, not two
        { Jan(5, 9), Jan(5, 18), "on 5 Jan" },
        { Jan(5, 9), Jan(5, 13), "on 5 Jan, 9:00 AM – 1:00 PM" },
        { Jan(5, 14), Jan(5, 18), "on 5 Jan, 2:00 PM – 6:00 PM" },
        { Jan(30, 9), Jan(31, 18), "30–31 Jan" },
        { Jan(31, 9), Jan(31, 18).AddDays(2), "31 Jan – 2 Feb" },
        { Jan(1, 9).AddDays(-2), Jan(2, 18), "30 Dec 2026 – 2 Jan" },
    };

    [Theory]
    [MemberData(nameof(Periods))]
    public void Dates_read_naturally_in_the_companys_own_days(DateTimeOffset start, DateTimeOffset end, string text)
    {
        var schedule = new EffectiveWorkSchedule(new TimeOnly(9, 0), new TimeOnly(18, 0), 60, new HashSet<int> { 1, 2, 3, 4, 5 }, EffectiveWorkSchedule.SourceLegalEntity);

        TimeOffPeriod.Of(new LeaveRequest { StartAt = start, EndAt = end }, TimeZoneInfo.CreateCustomTimeZone("t", Colombo, "t", "t"), schedule, Jan(1, 9))
            .Text.Should().Be(text);
    }

    // ---- employee list hover ----------------------------------------------------------------------

    [Theory]
    [InlineData(5, 8, false)]   // before it starts
    [InlineData(5, 9, true)]
    [InlineData(6, 2, true)]    // still 5 January in UTC
    [InlineData(7, 17, true)]
    [InlineData(7, 18, false)]  // over
    public async Task Someone_shows_as_away_only_while_they_are(int day, int hour, bool away)
    {
        var f = new Fixture();

        var result = await f.Reader(f.Request).ListLastDaysAsync(f.TenantId, f.Company.Id, [f.Away.Id], Jan(day, hour), default);

        result.Should().BeEquivalentTo(away ? new Dictionary<Guid, DateOnly> { [f.Away.Id] = new(2027, 1, 7) } : []);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(7, false)]  // the rest was cancelled from the 7th
    public async Task A_partly_cancelled_time_off_ends_the_day_before_its_cancellation(int day, bool away)
    {
        var f = new Fixture();
        f.Request.PartialCancelEffectiveDate = new DateOnly(2027, 1, 7);

        var result = await f.Reader(partly: f.Request).ListLastDaysAsync(f.TenantId, f.Company.Id, [f.Away.Id], Jan(day, 10), default);

        result.Should().BeEquivalentTo(away ? new Dictionary<Guid, DateOnly> { [f.Away.Id] = new(2027, 1, 6) } : []);
    }
}
