using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Access;
using ONEVO.Application.Features.CoreHr.Employee.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Application.Features.TimeAttendance.Schedules.Commands.AddEmployeeWorkSchedule;
using ONEVO.Application.Features.TimeAttendance.Schedules.Commands.DeleteEmployeeWorkSchedule;
using ONEVO.Application.Features.TimeAttendance.Schedules.Commands.UpdateEmployeeWorkSchedule;
using ONEVO.Application.Features.TimeAttendance.Schedules.Queries.GetEmployeeWorkSchedule;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using Xunit;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;
using VisibleEmployees = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

public class EmployeeWorkScheduleHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 9);

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _callerEmployeeId = Guid.NewGuid();
    private readonly Employee _target;
    private readonly LegalEntity _legalEntity;

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeViewAccess> _viewAccess = new();
    private readonly Mock<CommonEmployees> _employees = new();
    private readonly Mock<VisibleEmployees> _visible = new();
    private readonly Mock<IEmployeeVisibilityScopeResolver> _scopes = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<IEmployeeWorkScheduleRepository> _repo = new();
    private readonly Mock<INotificationDispatcher> _notifications = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    public EmployeeWorkScheduleHandlerTests()
    {
        _legalEntity = new LegalEntity
        {
            Id = Guid.NewGuid(), TenantId = _tenantId, Name = "Acme", Timezone = "UTC",
            WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(17, 0), BreakDurationMinutes = 60,
            StandardWorkingDays = "[1,2,3,4,5]"
        };
        _target = new Employee
        {
            Id = Guid.NewGuid(), TenantId = _tenantId, UserId = Guid.NewGuid(), FirstName = "Dana",
            LegalEntityId = _legalEntity.Id
        };

        _user.SetupGet(u => u.IsAuthenticated).Returns(true);
        _user.SetupGet(u => u.TenantId).Returns(_tenantId);
        _user.SetupGet(u => u.UserId).Returns(_userId);
        _user.Setup(u => u.HasPermission(PermissionCatalog.Employees.Write)).Returns(true);
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _clock.SetupGet(c => c.Today).Returns(Today);

        _employees.Setup(e => e.GetByIdAsync(_tenantId, _target.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_target);
        _employees.Setup(e => e.GetByUserIdAsync(_tenantId, _userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = _callerEmployeeId, TenantId = _tenantId, UserId = _userId });
        _legalEntities.Setup(l => l.GetByIdForTenantAsync(_tenantId, _legalEntity.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_legalEntity);
        _viewAccess.Setup(v => v.CanViewAsync(_target.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repo.Setup(r => r.ListForEmployeeAsync(_tenantId, _target.Id, It.IsAny<CancellationToken>())).ReturnsAsync([]);

        UseTeamCoverage();
        MakeVisible(_target.Id);
    }

    // ---------- helpers ----------

    private void UseTeamCoverage() =>
        _scopes.Setup(s => s.ResolveAsync(_tenantId, _userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeVisibilityScope(false, _callerEmployeeId, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));

    // The shape the real resolver returns for an owner / HR admin: the flag stays false and company-wide
    // coverage is listed per legal entity.
    private void UseCompanyCoverage(Guid? legalEntityId = null) =>
        _scopes.Setup(s => s.ResolveAsync(_tenantId, _userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeVisibilityScope(false, _callerEmployeeId, new HashSet<Guid>(), new HashSet<Guid>(),
                new HashSet<Guid> { legalEntityId ?? _legalEntity.Id }));

    private void MakeVisible(Guid employeeId) =>
        _visible.Setup(v => v.GetVisibleByIdAsync(_tenantId, It.IsAny<EmployeeVisibilityScope>(), employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeListItemResponse(employeeId, "E1", "Someone", "a@b.c", null, null, null, null,
                _legalEntity.Id, "Acme", "Full time", "active", null, null));

    private void MakeNotVisible(Guid employeeId) =>
        _visible.Setup(v => v.GetVisibleByIdAsync(_tenantId, It.IsAny<EmployeeVisibilityScope>(), employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmployeeListItemResponse?)null);

    private EmployeeWorkScheduleAccess Access() =>
        new(_user.Object, _employees.Object, _visible.Object, _scopes.Object);

    private GetEmployeeWorkScheduleQueryHandler GetHandler() =>
        new(_user.Object, _viewAccess.Object, Access(), _employees.Object, _legalEntities.Object, _repo.Object, _clock.Object);

    private AddEmployeeWorkScheduleCommandHandler AddHandler() =>
        new(_user.Object, Access(), _employees.Object, _legalEntities.Object, _repo.Object, _notifications.Object, _clock.Object);

    private UpdateEmployeeWorkScheduleCommandHandler UpdateHandler() =>
        new(_user.Object, Access(), _employees.Object, _legalEntities.Object, _repo.Object, _notifications.Object, _clock.Object);

    private DeleteEmployeeWorkScheduleCommandHandler DeleteHandler() =>
        new(_user.Object, Access(), _employees.Object, _legalEntities.Object, _repo.Object, _clock.Object);

    private AddEmployeeWorkScheduleCommand AddCommand(Guid employeeId, DateOnly effectiveFrom) =>
        new(employeeId, effectiveFrom, false, new TimeOnly(8, 0), new TimeOnly(16, 0), 30, [1, 2, 3, 4, 5]);

    private EmployeeWorkSchedule Version(DateOnly effectiveFrom, bool companyDefault = false) => new()
    {
        Id = Guid.NewGuid(), TenantId = _tenantId, EmployeeId = _target.Id, EffectiveFrom = effectiveFrom,
        UsesCompanyDefault = companyDefault,
        Start = companyDefault ? null : new TimeOnly(10, 0),
        End = companyDefault ? null : new TimeOnly(18, 0),
        BreakMinutes = companyDefault ? null : 45,
        WorkingDays = "[1,2,3,4]"
    };

    private void Stored(EmployeeWorkSchedule version) =>
        _repo.Setup(r => r.GetByIdAsync(_tenantId, _target.Id, version.Id, It.IsAny<CancellationToken>())).ReturnsAsync(version);

    // ---------- GET ----------

    [Fact]
    public async Task Get_NotVisible_Returns403()
    {
        _viewAccess.Setup(v => v.CanViewAsync(_target.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await GetHandler().Handle(new GetEmployeeWorkScheduleQuery(_target.Id), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Get_Visible_ReturnsCurrentFromSelector_AndCanEditFromAccess()
    {
        var past = Version(Today.AddDays(-10));
        var future = Version(Today.AddDays(5), companyDefault: true);
        _repo.Setup(r => r.ListForEmployeeAsync(_tenantId, _target.Id, It.IsAny<CancellationToken>())).ReturnsAsync([future, past]);

        var result = await GetHandler().Handle(new GetEmployeeWorkScheduleQuery(_target.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        var body = result.Value!;
        body.Today.Should().Be(Today);
        body.CanEdit.Should().BeTrue();
        body.Current.Source.Should().Be(EffectiveWorkSchedule.SourceEmployee);
        body.Current.Start.Should().Be(new TimeOnly(10, 0));
        body.Current.End.Should().Be(new TimeOnly(18, 0));
        body.Current.BreakMinutes.Should().Be(45);
        body.Current.WorkingDays.Should().Equal(1, 2, 3, 4);
        body.Current.EffectiveFrom.Should().Be(past.EffectiveFrom);
        body.CompanyDefault.Source.Should().Be(EffectiveWorkSchedule.SourceLegalEntity);
        body.CompanyDefault.Start.Should().Be(new TimeOnly(9, 0));
        body.CompanyDefault.WorkingDays.Should().Equal(1, 2, 3, 4, 5);
        body.Versions.Select(v => v.Id).Should().Equal(past.Id, future.Id);
        body.Versions[0].IsEditable.Should().BeFalse();
        body.Versions[1].IsEditable.Should().BeTrue();
        body.Versions[1].UsesCompanyDefault.Should().BeTrue();
    }

    [Fact]
    public async Task Get_VisibleWithoutWrite_CanEditFalse()
    {
        _user.Setup(u => u.HasPermission(PermissionCatalog.Employees.Write)).Returns(false);

        var result = await GetHandler().Handle(new GetEmployeeWorkScheduleQuery(_target.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.CanEdit.Should().BeFalse();
        result.Value.Current.Source.Should().Be(EffectiveWorkSchedule.SourceLegalEntity);
        result.Value.Current.EffectiveFrom.Should().BeNull();
    }

    [Fact]
    public async Task Get_EmployeeWithoutLegalEntity_Returns422()
    {
        _target.LegalEntityId = null;

        var result = await GetHandler().Handle(new GetEmployeeWorkScheduleQuery(_target.Id), CancellationToken.None);

        result.StatusCode.Should().Be(422);
        result.Error.Should().Be("This employee has no legal entity, so a work schedule can't be set.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SomeoneOnAShift_IsEditableOnlyByWhoeverManagesShifts(bool managesShifts)
    {
        var shifts = new Mock<IShiftRepository>();
        shifts.Setup(s => s.IsOnShiftAsync(_tenantId, _target.Id, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var shiftAccess = new Mock<IShiftAccess>();
        shiftAccess.Setup(a => a.ManageAsync(_legalEntity.Id, It.IsAny<CancellationToken>())).ReturnsAsync(managesShifts
            ? Result<ShiftCompany>.Success(new ShiftCompany(_legalEntity, Today, true, null))
            : Result<ShiftCompany>.Forbidden());
        var access = new EmployeeWorkScheduleAccess(
            _user.Object, _employees.Object, _visible.Object, _scopes.Object, shifts.Object, _clock.Object, shiftAccess.Object);

        (await access.CanEditAsync(_target.Id, CancellationToken.None)).Should().Be(managesShifts);
    }

    // ---------- ADD ----------

    [Fact]
    public async Task Add_EffectiveFromYesterday_Fails()
    {
        var result = await AddHandler().Handle(AddCommand(_target.Id, Today.AddDays(-1)), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("The start date must be today or later.");
        _repo.Verify(r => r.Add(It.IsAny<EmployeeWorkSchedule>()), Times.Never);
    }

    [Fact]
    public async Task Add_Today_Succeeds()
    {
        EmployeeWorkSchedule? added = null;
        _repo.Setup(r => r.Add(It.IsAny<EmployeeWorkSchedule>())).Callback<EmployeeWorkSchedule>(s => added = s);

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        added.Should().NotBeNull();
        added!.Id.Should().Be(result.Value);
        added.TenantId.Should().Be(_tenantId);
        added.EmployeeId.Should().Be(_target.Id);
        added.EffectiveFrom.Should().Be(Today);
        added.Start.Should().Be(new TimeOnly(8, 0));
        added.End.Should().Be(new TimeOnly(16, 0));
        added.BreakMinutes.Should().Be(30);
        added.WorkingDays.Should().Be("[1,2,3,4,5]");
        added.CreatedByUserId.Should().Be(_userId);
        added.CreatedAt.Should().Be(Now);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Add_CompanyDefault_ClearsTimeFields()
    {
        EmployeeWorkSchedule? added = null;
        _repo.Setup(r => r.Add(It.IsAny<EmployeeWorkSchedule>())).Callback<EmployeeWorkSchedule>(s => added = s);

        var result = await AddHandler().Handle(
            new AddEmployeeWorkScheduleCommand(_target.Id, Today, true, new TimeOnly(8, 0), new TimeOnly(16, 0), 30, []),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        added!.UsesCompanyDefault.Should().BeTrue();
        added.Start.Should().BeNull();
        added.End.Should().BeNull();
        added.BreakMinutes.Should().BeNull();
    }

    [Fact]
    public async Task Add_DuplicateDate_Fails()
    {
        _repo.Setup(r => r.ExistsOnDateAsync(_tenantId, _target.Id, Today.AddDays(3), null, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today.AddDays(3)), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("There is already a change on this date.");
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Add_NotInCoverage_Returns403()
    {
        MakeNotVisible(_target.Id);

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.StatusCode.Should().Be(403);
        _repo.Verify(r => r.Add(It.IsAny<EmployeeWorkSchedule>()), Times.Never);
    }

    [Fact]
    public async Task Add_WithoutWritePermission_Returns403()
    {
        _user.Setup(u => u.HasPermission(PermissionCatalog.Employees.Write)).Returns(false);

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Add_SelfWithTeamCoverage_Returns403()
    {
        // Self is visible (the repository returns it), but team coverage may not edit its own hours.
        var self = new Employee { Id = _callerEmployeeId, TenantId = _tenantId, UserId = _userId, LegalEntityId = _legalEntity.Id };
        _employees.Setup(e => e.GetByIdAsync(_tenantId, self.Id, It.IsAny<CancellationToken>())).ReturnsAsync(self);
        MakeVisible(self.Id);

        var result = await AddHandler().Handle(AddCommand(self.Id, Today), CancellationToken.None);

        result.StatusCode.Should().Be(403);
        _repo.Verify(r => r.Add(It.IsAny<EmployeeWorkSchedule>()), Times.Never);
    }

    [Fact]
    public async Task Add_SelfWithCompanyCoverage_Succeeds()
    {
        UseCompanyCoverage();
        var self = new Employee { Id = _callerEmployeeId, TenantId = _tenantId, UserId = _userId, LegalEntityId = _legalEntity.Id };
        _employees.Setup(e => e.GetByIdAsync(_tenantId, self.Id, It.IsAny<CancellationToken>())).ReturnsAsync(self);
        MakeVisible(self.Id);

        var result = await AddHandler().Handle(AddCommand(self.Id, Today), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        _repo.Verify(r => r.Add(It.IsAny<EmployeeWorkSchedule>()), Times.Once);
    }

    [Fact]
    public async Task Add_SelfWithCompanyCoverageOfAnotherLegalEntity_Returns403()
    {
        UseCompanyCoverage(Guid.NewGuid());
        var self = new Employee { Id = _callerEmployeeId, TenantId = _tenantId, UserId = _userId, LegalEntityId = _legalEntity.Id };
        _employees.Setup(e => e.GetByIdAsync(_tenantId, self.Id, It.IsAny<CancellationToken>())).ReturnsAsync(self);
        MakeVisible(self.Id);

        var result = await AddHandler().Handle(AddCommand(self.Id, Today), CancellationToken.None);

        result.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Add_EmployeeWithoutLegalEntity_Returns422()
    {
        _target.LegalEntityId = null;

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.StatusCode.Should().Be(422);
        result.Error.Should().Be("This employee has no legal entity, so a work schedule can't be set.");
    }

    [Fact]
    public async Task Add_SendsNotificationToEmployeeUser()
    {
        var result = await AddHandler().Handle(AddCommand(_target.Id, Today.AddDays(2)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        _notifications.Verify(n => n.SendTemplatedAsync(
            _tenantId, _target.UserId, "employee_work_schedule_changed",
            It.Is<IReadOnlyDictionary<string, string>>(p =>
                p.Count == 2 && p["effectiveFrom"] == "2026-12-11" && p["schedule"] == "08:00–16:00, Mon–Fri"),
            "employee_work_schedule", result.Value, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Add_EmployeeWithoutUser_DoesNotNotify_AndStillSucceeds()
    {
        _target.UserId = Guid.Empty;

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        _notifications.Verify(n => n.SendTemplatedAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(),
            It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Records "send" and "save" in call order. The dispatcher only stages notification rows, so a
    /// send after the save would never be persisted.</summary>
    private List<string> RecordSendAndSaveOrder()
    {
        var calls = new List<string>();
        _notifications.Setup(n => n.SendTemplatedAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(),
                It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("send")).Returns(Task.CompletedTask);
        _repo.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("save")).ReturnsAsync(1);
        return calls;
    }

    [Fact]
    public async Task Add_StagesNotificationBeforeSaving()
    {
        var calls = RecordSendAndSaveOrder();

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        calls.Should().Equal("send", "save");
    }

    [Fact]
    public async Task Add_ConcurrentDuplicateDate_Returns409()
    {
        _repo.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintConflictException(new InvalidOperationException("duplicate key")));

        var result = await AddHandler().Handle(AddCommand(_target.Id, Today), CancellationToken.None);

        result.StatusCode.Should().Be(409);
        result.Error.Should().Be("There is already a change on this date.");
    }

    // ---------- UPDATE ----------

    [Fact]
    public async Task Update_StagesNotificationBeforeSaving()
    {
        var version = Version(Today.AddDays(1));
        Stored(version);
        var calls = RecordSendAndSaveOrder();

        var result = await UpdateHandler().Handle(UpdateCommand(version.Id, Today.AddDays(1)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        calls.Should().Equal("send", "save");
    }

    [Fact]
    public async Task Update_ConcurrentDuplicateDate_Returns409()
    {
        var version = Version(Today.AddDays(1));
        Stored(version);
        _repo.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintConflictException(new InvalidOperationException("duplicate key")));

        var result = await UpdateHandler().Handle(UpdateCommand(version.Id, Today.AddDays(3)), CancellationToken.None);

        result.StatusCode.Should().Be(409);
        result.Error.Should().Be("There is already a change on this date.");
    }

    private UpdateEmployeeWorkScheduleCommand UpdateCommand(Guid versionId, DateOnly effectiveFrom) =>
        new(_target.Id, versionId, effectiveFrom, false, new TimeOnly(7, 30), new TimeOnly(15, 30), 30, [1, 3, 5]);

    [Fact]
    public async Task Update_VersionStartedYesterday_Fails()
    {
        var version = Version(Today.AddDays(-1));
        Stored(version);

        var result = await UpdateHandler().Handle(UpdateCommand(version.Id, Today.AddDays(1)), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("This change has already started and can't be edited.");
        version.Start.Should().Be(new TimeOnly(10, 0));
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_VersionStartingToday_Succeeds()
    {
        var version = Version(Today);
        Stored(version);

        var result = await UpdateHandler().Handle(UpdateCommand(version.Id, Today), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        version.Start.Should().Be(new TimeOnly(7, 30));
        version.End.Should().Be(new TimeOnly(15, 30));
        version.WorkingDays.Should().Be("[1,3,5]");
        version.UpdatedAt.Should().Be(Now);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _notifications.Verify(n => n.SendTemplatedAsync(
            _tenantId, _target.UserId, "employee_work_schedule_changed",
            It.Is<IReadOnlyDictionary<string, string>>(p => p["schedule"] == "07:30–15:30, Mon, Wed, Fri"),
            "employee_work_schedule", version.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Update_MovedOntoAnotherChangesDate_Fails()
    {
        var version = Version(Today.AddDays(2));
        Stored(version);
        _repo.Setup(r => r.ExistsOnDateAsync(_tenantId, _target.Id, Today.AddDays(4), version.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await UpdateHandler().Handle(UpdateCommand(version.Id, Today.AddDays(4)), CancellationToken.None);

        result.Error.Should().Be("There is already a change on this date.");
    }

    [Fact]
    public async Task Update_NotInCoverage_Returns403()
    {
        MakeNotVisible(_target.Id);
        var version = Version(Today.AddDays(2));
        Stored(version);

        var result = await UpdateHandler().Handle(UpdateCommand(version.Id, Today.AddDays(2)), CancellationToken.None);

        result.StatusCode.Should().Be(403);
    }

    // ---------- DELETE ----------

    [Fact]
    public async Task Delete_FutureVersion_RemovesIt()
    {
        var version = Version(Today.AddDays(3));
        Stored(version);

        var result = await DeleteHandler().Handle(new DeleteEmployeeWorkScheduleCommand(_target.Id, version.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        _repo.Verify(r => r.Remove(version), Times.Once);
        _repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Delete_VersionStartedYesterday_Fails()
    {
        var version = Version(Today.AddDays(-1));
        Stored(version);

        var result = await DeleteHandler().Handle(new DeleteEmployeeWorkScheduleCommand(_target.Id, version.Id), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("This change has already started and can't be deleted.");
        _repo.Verify(r => r.Remove(It.IsAny<EmployeeWorkSchedule>()), Times.Never);
    }

    [Fact]
    public async Task Delete_UnknownVersion_Returns404()
    {
        var result = await DeleteHandler().Handle(new DeleteEmployeeWorkScheduleCommand(_target.Id, Guid.NewGuid()), CancellationToken.None);

        result.StatusCode.Should().Be(404);
    }

    // ---------- schedule text ----------

    [Theory]
    [InlineData("[1,2,3,4,5]", "09:00–17:00, Mon–Fri")]
    [InlineData("[1,3,5]", "09:00–17:00, Mon, Wed, Fri")]
    [InlineData("[2]", "09:00–17:00, Tue")]
    [InlineData("[1,2,3,4,5,6,7]", "09:00–17:00, Mon–Sun")]
    [InlineData("[1,2,4,5,6]", "09:00–17:00, Mon, Tue, Thu–Sat")]
    public void ScheduleText_DescribesHoursAndDays(string days, string expected)
    {
        var version = new EmployeeWorkSchedule { Start = new TimeOnly(9, 0), End = new TimeOnly(17, 0), WorkingDays = days };

        EmployeeWorkScheduleText.Describe(version).Should().Be(expected);
    }

    [Fact]
    public void ScheduleText_CompanyDefaultRow_SaysCompanyDefaultHours()
    {
        EmployeeWorkScheduleText.Describe(new EmployeeWorkSchedule { UsesCompanyDefault = true })
            .Should().Be("Company default hours");
    }
}
