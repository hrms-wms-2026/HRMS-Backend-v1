using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Calendar.Services;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Application.Features.TimeAttendance.Shifts.Commands;
using ONEVO.Application.Features.TimeAttendance.Shifts.Queries;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Shifts;

/// <summary>The shift endpoints' handlers over an in-memory store. Today is Wed 23 Dec 2026; the assignments start on
/// Mon 4 Jan 2027.</summary>
public sealed class ShiftHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 23);
    private static readonly DateOnly Mon = new(2027, 1, 4);
    private static readonly int[] Weekdays = [1, 2, 3, 4, 5];

    private readonly Guid _tenant = Guid.NewGuid();
    private readonly LegalEntity _company;
    private readonly Guid _otherCompany = Guid.NewGuid();
    private readonly InMemoryShiftStore _store = new();
    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeVisibilityScopeResolver> _scopes = new();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<INotificationDispatcher> _notifications = new();
    private readonly Mock<ICalendarEventRepository> _events = new();
    private readonly Mock<ILeaveRequestReadRepository> _leave = new();
    private readonly Mock<ILeaveVisibilityScopeProvider> _leaveScope = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly ShiftAccess _access;
    private readonly ShiftScheduleReader _reader;
    private readonly ShiftCalendarReader _calendars;
    private readonly ShiftChangeWriter _writer;
    private readonly ShiftAssignmentService _service;

    private readonly ShiftDefinition _morning;
    private readonly ShiftDefinition _evening;
    private readonly ShiftPerson _nimal;
    private readonly ShiftPerson _ayesha;
    private readonly ShiftPerson _outsider;

    public ShiftHandlerTests()
    {
        _company = new LegalEntity
        {
            Id = Guid.NewGuid(), TenantId = _tenant, Name = "Acme", Timezone = "UTC", IsActive = true, WorkStartTime = new(9, 0),
            WorkEndTime = new(17, 0), BreakDurationMinutes = 60, StandardWorkingDays = "[1,2,3,4,5]",
        };
        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.SetupGet(u => u.TenantId).Returns(_tenant);
        _user.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        var companies = new Mock<ILegalEntityRepository>();
        companies.Setup(l => l.GetByIdForTenantAsync(_tenant, _company.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_company);
        _events.Setup(e => e.ListHolidayDatesAsync(_tenant, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _leave.Setup(l => l.ListApprovedCoveringAsync(_tenant, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _leaveScope.Setup(l => l.ResolveForCurrentUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveVisibilityScopeResolution(EmployeeVisibilityScope.Unrestricted(), null));
        var work = new Mock<IUnitOfWork>();
        work.Setup(w => w.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<Result<ShiftAssignmentResponse>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<Result<ShiftAssignmentResponse>>> f, CancellationToken ct) => f(ct));
        work.Setup(w => w.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<Result<ShiftResponse>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<Result<ShiftResponse>>> f, CancellationToken ct) => f(ct));
        work.Setup(w => w.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<Result<MediatR.Unit>>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<Result<MediatR.Unit>>> f, CancellationToken ct) => f(ct));

        _access = new ShiftAccess(_user.Object, companies.Object, _scopes.Object, _authority.Object, _store, _clock.Object);
        _reader = new ShiftScheduleReader(_user.Object, _store, _store);
        _calendars = new ShiftCalendarReader(_user.Object, _events.Object, _leave.Object, _leaveScope.Object);
        _writer = new ShiftChangeWriter(_user.Object, work.Object, _store, _notifications.Object, _clock.Object);
        _service = new ShiftAssignmentService(_user.Object, _store, _reader, _calendars, _writer, _clock.Object);

        _morning = _store.Put(TestShifts.Create("Morning", new(6, 0), new(14, 0), 30, _company.Id));
        _evening = _store.Put(TestShifts.Create("Evening", new(14, 0), new(22, 0), 30, _company.Id));
        _nimal = Person("Nimal");
        _ayesha = Person("Ayesha");
        _outsider = Person("Zed");
        _store.People[_company.Id] = [_nimal, _ayesha];
        _store.People[_otherCompany] = [_outsider];
        AsHr();
    }

    private static ShiftPerson Person(string name) =>
        new(Guid.NewGuid(), Guid.NewGuid(), name, name.ToUpperInvariant(), null, null, null, null, new DateOnly(2020, 1, 1), null);

    private void As(string? permission, params Guid[] companyWide)
    {
        _user.Setup(u => u.HasPermission(It.IsAny<string>())).Returns((string p) => p == permission);
        _scopes.Setup(s => s.ResolveAsync(_tenant, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeVisibilityScope(false, null, new HashSet<Guid>(), new HashSet<Guid>(), companyWide.ToHashSet()));
    }

    private void Covers(params Guid[] employees) =>
        _authority.Setup(a => a.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeAuthorityVisibilityScope(Guid.Empty, _company.Id, true, employees));

    private void AsHr() => As(PermissionCatalog.Employees.Write, _company.Id);

    private void AsManagerOf(params Guid[] employees)
    {
        As(PermissionCatalog.Attendance.Read);
        Covers(employees);
    }

    private Task<Result<ShiftPreviewResponse>> Preview(ShiftDefinition? shift, DateOnly? to = null, params Guid[] people) =>
        new PreviewShiftAssignmentCommandHandler(_access, _service).Handle(
            new PreviewShiftAssignmentCommand(_company.Id, shift?.Shift.Id, Weekdays, Mon, to, people), default);

    private Task<Result<ShiftAssignmentResponse>> Assign(ShiftDefinition? shift, DateOnly? to, params ShiftAssignmentRow[] rows) =>
        new AssignShiftCommandHandler(_access, _service).Handle(
            new AssignShiftCommand(_company.Id, shift?.Shift.Id, Weekdays, Mon, to, rows), default);

    private async Task<ShiftAssignmentRow> Row(ShiftPerson person, ShiftDefinition shift, bool change = true, params ShiftDayEdit[] days) =>
        new(person.Id, (await Preview(shift, null, person.Id)).Value!.Rows.Single().Version, change, days);

    private Task<Result<MediatR.Unit>> SetDay(ShiftPerson person, DateOnly date, ShiftDefinition? shift) =>
        new SetShiftDayCommandHandler(_access, Days()).Handle(new SetShiftDayCommand(_company.Id, person.Id, date, shift?.Shift.Id), default);

    private ShiftDayService Days() => new(_user.Object, _store, _reader, _writer, _clock.Object);

    private Task<Result<ShiftWeekResponse>> Week(DateOnly from, DateOnly? to = null) =>
        new GetShiftWeekQueryHandler(_user.Object, _access, _store, _reader, _calendars)
            .Handle(new GetShiftWeekQuery(_company.Id, from, to, null, null, 1, 25), default);

    private void VerifyBell(ShiftPerson person, Times times) => _notifications.Verify(n => n.SendTemplatedAsync(
        _tenant, person.UserId, "employee_work_schedule_changed", It.IsAny<IReadOnlyDictionary<string, string>>(),
        It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), times);

    [Fact]
    public async Task Week_WithAnEndDate_ReturnsExactlyThatRange()
    {
        var range = (await Week(new(2027, 1, 6), new(2027, 1, 19))).Value!;

        range.From.Should().Be(new DateOnly(2027, 1, 6));
        range.To.Should().Be(new DateOnly(2027, 1, 19));
        range.Rows.Should().NotBeEmpty().And.OnlyContain(r =>
            r.Days.Count == 14 && r.Days[0].Date == new DateOnly(2027, 1, 6) && r.Days[13].Date == new DateOnly(2027, 1, 19));
        (await Week(new(2027, 1, 6))).Value!.From.Should().Be(new DateOnly(2027, 1, 4));
    }

    [Fact]
    public async Task Week_FilteredByShift_FindsRegularAndOneDayShifts_AndCountsOnlyThem()
    {
        _store.Put(TestShifts.Regular(_nimal.Id, new(2026, 12, 14), _morning));
        _store.Put(TestShifts.Day(_ayesha.Id, new(2027, 1, 6), _evening));

        (await Names(_morning.Shift.Id)).Should().Equal("Nimal");
        (await Names(_evening.Shift.Id)).Should().Equal("Ayesha");
        // The evening day is outside these dates.
        (await Names(_evening.Shift.Id, new(2027, 1, 7), new(2027, 1, 8))).Should().BeEmpty();
        (await Names(null)).Should().Equal("Ayesha");

        async Task<IEnumerable<string>> Names(Guid? shiftId, DateOnly? from = null, DateOnly? to = null)
        {
            var week = (await new GetShiftWeekQueryHandler(_user.Object, _access, _store, _reader, _calendars).Handle(
                new GetShiftWeekQuery(_company.Id, from ?? new(2027, 1, 4), to, null, null, 1, 25, shiftId, shiftId is null), default)).Value!;
            week.Total.Should().Be(week.Rows.Count);
            return week.Rows.Select(r => r.Name);
        }
    }

    [Theory]
    [InlineData(31, true)]
    [InlineData(32, false)]
    [InlineData(0, false)]
    public async Task Week_AllowsOneToThirtyOneDays(int days, bool allowed) =>
        (await Week(new(2027, 1, 1), new DateOnly(2027, 1, 1).AddDays(days - 1))).IsSuccess.Should().Be(allowed);

    [Fact]
    public async Task Preview_ShowsNowAndWill_AndWritesNothing()
    {
        _store.Put(TestShifts.Regular(_nimal.Id, new(2026, 12, 14), _morning));
        _store.Put(TestShifts.Day(_nimal.Id, new(2027, 1, 6), _evening));

        var rows = (await Preview(_evening, null, _nimal.Id, _ayesha.Id)).Value!.Rows;

        var nimal = rows.Single(r => r.EmployeeId == _nimal.Id);
        nimal.SuggestedAction.Should().Be("choose");
        nimal.Now.Name.Should().Be("Morning");
        nimal.OneDayChanges.Should().Be(1);
        nimal.Replaced.Should().Equal("6 Jan · Evening one-day change — Removed");
        nimal.NowDays.Select(d => d.Name).Take(7).Should().Equal("Morning", "Morning", "Evening", "Morning", "Morning", "Off", "Off");
        nimal.WillDays.Select(d => d.Name).Take(7).Should().Equal("Evening", "Evening", "Evening", "Evening", "Evening", "Off", "Off");
        rows.Single(r => r.EmployeeId == _ayesha.Id).SuggestedAction.Should().Be("change");
        _store.Saves.Should().Be(0);
        _store.Overrides.Should().HaveCount(1);
    }

    [Fact]
    public async Task Preview_Temporary_SaysWhatPeopleReturnTo_AndWhatStays()
    {
        _store.Put(TestShifts.Regular(_nimal.Id, new(2026, 12, 14), _morning));
        _store.Put(TestShifts.Temporary(_nimal.Id, new(2027, 1, 18), new(2027, 1, 22), _evening));

        var row = (await Preview(_evening, new(2027, 1, 15), _nimal.Id)).Value!.Rows.Single();

        row.ReturnsTo.Should().Be("Morning");
        row.Kept.Should().Equal("18–22 Jan planned temporary Evening shift stays");
        row.Replaced.Should().BeEmpty();
    }

    [Fact]
    public async Task Assign_ChangesSkipsAndLeavesAlone_WithHistoryAndBell()
    {
        var already = Person("Tharindu");
        _store.People[_company.Id].Add(already);
        _store.Put(TestShifts.Regular(already.Id, new(2026, 12, 14), _evening));

        var result = await Assign(_evening, null,
            await Row(_nimal, _evening, true, new ShiftDayEdit(new(2027, 1, 6), null)), await Row(_ayesha, _evening, change: false), await Row(already, _evening));

        result.Value.Should().BeEquivalentTo(new ShiftAssignmentResponse(true, 1, 1, 1, []));
        var version = _store.Versions.Values.Single(v => v.EmployeeId == _nimal.Id);
        version.ShiftId.Should().Be(_evening.Shift.Id);
        version.Start.Should().BeNull("the hours stay on the shift");
        _store.Overrides.Values.Should().ContainSingle(o => o.EmployeeId == _nimal.Id && o.ShiftId == null);
        _store.Changes.Select(c => (c.Kind, c.Before, c.After)).Should().Equal(
            ("regular", "Company hours 09:00–17:00", "Evening 14:00–22:00"), ("day", "Evening 14:00–22:00", "Off"));
        _store.Locks.Should().Equal(_company.Id);
        VerifyBell(_nimal, Times.Once());
        VerifyBell(_ayesha, Times.Never());
        VerifyBell(already, Times.Never());
    }

    [Fact]
    public async Task Assign_NamesTheOneDayChangeItReplaced_InTheHistory()
    {
        (await SetDay(_nimal, Mon.AddDays(1), null)).IsSuccess.Should().BeTrue();

        var result = await Assign(_evening, Mon.AddDays(11), await Row(_nimal, _evening));

        result.IsSuccess.Should().BeTrue(result.Error);
        _store.Changes.Single(c => c.Kind == "temporary")
            .Details.Should().EndWith("Replaced: 5 Jan · Off one-day change — Removed");
    }

    [Fact]
    public async Task Assign_WhenAnyoneChangedSinceTheReview_SavesNothing()
    {
        var nimal = await Row(_nimal, _evening);
        var ayesha = await Row(_ayesha, _evening, change: false);
        _store.Put(TestShifts.Regular(_ayesha.Id, Today, _morning));

        var result = await Assign(_evening, null, nimal, ayesha);

        result.Value!.Saved.Should().BeFalse();
        result.Value.StaleEmployeeIds.Should().Equal(_ayesha.Id);
        _store.Saves.Should().Be(0);
        _store.Versions.Values.Should().OnlyContain(v => v.EmployeeId == _ayesha.Id);
        VerifyBell(_nimal, Times.Never());
    }

    [Fact]
    public async Task Assign_WhenTheShiftGotNewHoursSinceTheReview_IsStale()
    {
        var row = await Row(_nimal, _evening);
        _store.Put(_evening.WithTimesFrom(Mon, new(15, 0), new(23, 0)));

        (await Assign(_evening, null, row)).Value!.Saved.Should().BeFalse();
    }

    [Fact]
    public async Task Assign_RefusesPeopleShiftsAndDaysThatDoNotBelong()
    {
        var foreign = _store.Put(TestShifts.Create("Foreign", new(1, 0), new(2, 0), 0, _otherCompany));
        var inactive = _store.Put(TestShifts.Create("Old", new(1, 0), new(2, 0), 0, _company.Id));
        inactive.Shift.IsActive = false;
        var ok = await Row(_nimal, _evening);

        (await Assign(_evening, null, ok with { EmployeeId = _outsider.Id })).StatusCode.Should().Be(422);
        (await Assign(foreign, null, ok)).Error.Should().Be(ShiftAssignmentService.ShiftNotFound);
        (await Assign(inactive, null, ok)).Error.Should().Be(ShiftAssignmentService.ShiftInactive);
        (await Assign(_evening, null, ok with { Days = [new(Mon, foreign.Shift.Id)] })).StatusCode.Should().Be(422);
        (await Assign(_evening, Mon.AddDays(4), ok with { Days = [new(Mon.AddDays(5), null)] })).Error.Should().Be(ShiftAssignmentService.DayOutside);
        _store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task Assign_InThePast_IsRefused()
    {
        var result = await new AssignShiftCommandHandler(_access, _service).Handle(new AssignShiftCommand(
            _company.Id, _evening.Shift.Id, Weekdays, Today.AddDays(-1), null, [await Row(_nimal, _evening)]), default);

        result.Error.Should().Be(ShiftAssignmentService.StartInPast);
    }

    [Fact]
    public async Task OnlyCompanyWideHr_CanChangeAnything()
    {
        var row = await Row(_nimal, _evening);
        Covers(_nimal.Id);
        void Denied<T>(Result<T> r) => r.StatusCode.Should().Be(403);

        foreach (var actor in new Action[] { () => As(PermissionCatalog.Employees.Write), () => As(PermissionCatalog.Employees.Write, _otherCompany), () => As(PermissionCatalog.Attendance.Read, _company.Id), () => As(null, _company.Id) })
        {
            actor();
            Denied(await Preview(_evening, null, _nimal.Id));
            Denied(await Assign(_evening, null, row));
            Denied(await SetDay(_nimal, Mon, _evening));
            Denied(await new ClearShiftDayCommandHandler(_access, Days()).Handle(new(_company.Id, _nimal.Id, Mon), default));
            Denied(await new ListShiftPeopleQueryHandler(_user.Object, _access, _store).Handle(new(_company.Id), default));
            Denied(await Create("Night"));
            Denied(await Update(null));
            Denied(await new SetShiftActiveCommandHandler(_user.Object, _access, _store, _writer, _clock.Object).Handle(new(_company.Id, _morning.Shift.Id, false), default));
        }
        _store.Saves.Should().Be(0);
    }

    [Fact]
    public async Task HrWhoCoversEveryDepartment_ManagesLikeCompanyWideHr_UntilSomeoneIsLeftOut()
    {
        As(PermissionCatalog.Employees.Write);
        Covers(_nimal.Id, _ayesha.Id);
        (await Week(Mon)).Value!.CanManage.Should().BeTrue();
        (await Create("Night")).IsSuccess.Should().BeTrue();

        // A manager who sees everyone but may not edit employees stays read-only.
        AsManagerOf(_nimal.Id, _ayesha.Id);
        (await Week(Mon)).Value!.CanManage.Should().BeFalse();

        As(PermissionCatalog.Employees.Write);
        _store.People[_company.Id] = [_nimal, _ayesha, Person("New")];
        (await Week(Mon)).Value!.CanManage.Should().BeFalse();
        (await Create("Late")).StatusCode.Should().Be(403);

        // Alone in the company: nobody else to answer to, but still not company-wide HR.
        _store.People[_company.Id] = [_nimal];
        Covers(_nimal.Id);
        (await Week(Mon)).Value!.CanManage.Should().BeFalse();
    }

    [Fact]
    public async Task Manager_SeesOnlyTheirPeople_AndNoHistoryOfOthers()
    {
        AsManagerOf(_nimal.Id);
        var history = new GetShiftHistoryQueryHandler(_user.Object, _access, _store);

        var week = (await Week(Mon)).Value!;

        week.CanManage.Should().BeFalse();
        week.Rows.Select(r => r.EmployeeId).Should().Equal(_nimal.Id);
        (await history.Handle(new(_company.Id, _nimal.Id), default)).IsSuccess.Should().BeTrue();
        (await history.Handle(new(_company.Id, _ayesha.Id), default)).StatusCode.Should().Be(404);
        (await new ListShiftsQueryHandler(_user.Object, _access, _store).Handle(new(_company.Id), default))
            .Value!.Should().OnlyContain(s => s.EmployeeCount == null);
        As(null);
        (await Week(Mon)).StatusCode.Should().Be(403);
        (await history.Handle(new(_company.Id, _nimal.Id), default)).StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Week_ShowsHolidayLeaveOffAndOneDayChange()
    {
        _store.Put(TestShifts.Regular(_nimal.Id, new(2026, 12, 14), _morning));
        _store.Put(TestShifts.Day(_nimal.Id, new(2027, 1, 6), _evening));
        _events.Setup(e => e.ListHolidayDatesAsync(_tenant, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync([new DateOnly(2027, 1, 8)]);
        _leave.Setup(l => l.ListApprovedCoveringAsync(_tenant, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LeaveRequest { EmployeeId = _nimal.Id, StartAt = new(2027, 1, 7, 0, 0, 0, TimeSpan.Zero), EndAt = new(2027, 1, 8, 0, 0, 0, TimeSpan.Zero) }]);

        var row = (await Week(Mon.AddDays(3))).Value!.Rows.Single(r => r.EmployeeId == _nimal.Id);

        row.Days.Select(d => d.State).Should().Equal("shift", "shift", "shift", "leave", "holiday", "off", "off");
        row.Days[2].IsOneDayChange.Should().BeTrue();
        row.Regular.Name.Should().Be("Morning");
    }

    [Fact]
    public async Task Week_HidesLeaveTheCallerMayNotSee()
    {
        _leaveScope.Setup(l => l.ResolveForCurrentUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LeaveVisibilityScopeResolution(null, LeaveVisibilityScopeFailure.NoLeaveReadPermission));

        await Week(Mon);

        _leave.Verify(l => l.ListApprovedCoveringAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OneDayChange_SetReplaceAndTakeBack()
    {
        _store.Put(TestShifts.Regular(_nimal.Id, new(2026, 12, 14), _morning));

        (await SetDay(_nimal, Mon, _evening)).IsSuccess.Should().BeTrue();
        (await SetDay(_nimal, Mon, null)).IsSuccess.Should().BeTrue();
        _store.Overrides.Values.Should().ContainSingle().Which.ShiftId.Should().BeNull();
        (await SetDay(_nimal, Mon, null)).IsSuccess.Should().BeTrue();
        await new ClearShiftDayCommandHandler(_access, Days()).Handle(new(_company.Id, _nimal.Id, Mon), default);

        _store.Overrides.Should().BeEmpty();
        _store.Changes.Select(c => $"{c.Before} > {c.After}").Should().Equal(
            "Morning 06:00–14:00 > Evening 14:00–22:00", "Evening 14:00–22:00 > Off", "Off > Morning 06:00–14:00");
        VerifyBell(_nimal, Times.Exactly(3));
    }

    [Fact]
    public async Task OneDayChange_RefusesPastDatesAndOtherCompanies()
    {
        (await SetDay(_nimal, Today.AddDays(-1), _evening)).Error.Should().Be(ShiftDayService.PastDate);
        (await SetDay(_outsider, Mon, _evening)).StatusCode.Should().Be(404);
        var foreign = _store.Put(TestShifts.Create("Foreign", new(1, 0), new(2, 0), 0, _otherCompany));
        (await SetDay(_nimal, Mon, foreign)).StatusCode.Should().Be(422);
        _store.Overrides.Should().BeEmpty();
    }

    private Task<Result<ShiftResponse>> Create(string name) =>
        new CreateShiftCommandHandler(_user.Object, _access, _store, _writer, _clock.Object).Handle(
            new CreateShiftCommand(_company.Id, name, "red", new ShiftHoursInput(new(8, 0), new(12, 0), 0), true), default);

    private Task<Result<ShiftResponse>> Update(ShiftHoursChange? hours, string name = "Morning") =>
        new UpdateShiftCommandHandler(_user.Object, _access, _store, _writer, _clock.Object).Handle(
            new UpdateShiftCommand(_company.Id, _morning.Shift.Id, name, "green", true, hours), default);

    [Fact]
    public async Task ShiftNames_AreUniqueIgnoringCase()
    {
        (await Create(" morning ")).StatusCode.Should().Be(409);
        (await Update(null, "EVENING")).StatusCode.Should().Be(409);
        (await Create("Late")).Value!.Name.Should().Be("Late");
    }

    [Fact]
    public async Task NewHours_StartOnTheirDate_AndTellThePeopleOnTheShift()
    {
        _store.Put(TestShifts.Regular(_nimal.Id, new(2026, 12, 14), _morning));

        var updated = (await Update(new ShiftHoursChange(Mon, new(7, 0), new(15, 0), 30))).Value!;

        updated.Start.Should().Be(new TimeOnly(6, 0), "today's hours are unchanged");
        updated.UpcomingTimes.Should().ContainSingle().Which.From.Should().Be(Mon);
        _store.Changes.Should().ContainSingle(c => c.Kind == "times" && c.EmployeeId == _nimal.Id && c.StartsOn == Mon);
        VerifyBell(_nimal, Times.Once());
        VerifyBell(_ayesha, Times.Never());
        (await Update(new ShiftHoursChange(Today.AddDays(-1), new(7, 0), new(15, 0), 30))).StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task RenamingAShift_KeepsAnUpcomingChangeOfHours()
    {
        await Update(new ShiftHoursChange(Mon, new(7, 0), new(15, 0), 30));

        (await Update(null, "Early")).Value!.UpcomingTimes.Should().ContainSingle();
    }

    [Theory]
    [InlineData("22:00", "06:00", 0, false)]
    [InlineData("06:00", "06:00", 0, false)]
    [InlineData("06:00", "07:00", 60, false)]
    [InlineData("06:00", "14:00", 30, true)]
    public void ShiftHours_MustEndAfterTheyStart_WithAShorterBreak(string start, string end, int breakMinutes, bool valid) =>
        new CreateShiftCommandValidator().Validate(new CreateShiftCommand(
            _company.Id, "X", "blue", new ShiftHoursInput(TimeOnly.Parse(start), TimeOnly.Parse(end), breakMinutes), true)).IsValid.Should().Be(valid);

    [Fact]
    public void AssignmentRules_RejectBadInput()
    {
        bool Ok(AssignShiftCommand c) => new AssignShiftCommandValidator().Validate(c).IsValid;
        var row = new ShiftAssignmentRow(_nimal.Id, "v", true, []);
        var good = new AssignShiftCommand(_company.Id, _evening.Shift.Id, Weekdays, Mon, null, [row]);

        Ok(good).Should().BeTrue();
        Ok(good with { WorkingDays = [] }).Should().BeFalse();
        Ok(good with { WorkingDays = [8] }).Should().BeFalse();
        Ok(good with { EndsOn = Mon.AddDays(-1) }).Should().BeFalse();
        Ok(good with { ShiftId = null, WorkingDays = [], EndsOn = Mon }).Should().BeFalse();
        Ok(good with { ShiftId = null, WorkingDays = [] }).Should().BeTrue();
        Ok(good with { Employees = [] }).Should().BeFalse();
        Ok(good with { Employees = [row, row] }).Should().BeFalse();
        Ok(good with { Employees = [row with { Days = [new(Mon, null), new(Mon, null)] }] }).Should().BeFalse();
    }
}
