using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Calendar.Services;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Application.Features.TimeAttendance.Shifts.Commands;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;
using Xunit;

namespace ONEVO.Tests.Integration.SqlServerMigration;

/// <summary>Shift changes on a real SQL Server with the runtime login: replaced rows, the per-company lock, tenant
/// isolation and the queries of EfShiftRepository.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class ShiftAssignmentSqlServerTests(SqlServerFixture fixture) : IAsyncLifetime
{
    private static readonly DateOnly Mon = new(2027, 1, 4);
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _user = Guid.NewGuid();
    private readonly LegalEntity _company = new() { Id = Guid.NewGuid(), Timezone = "UTC", WorkStartTime = new(9, 0), WorkEndTime = new(17, 0), StandardWorkingDays = "[1,2,3,4,5]" };
    private readonly Guid _employee = Guid.NewGuid();
    private readonly Guid _shift = Guid.NewGuid();
    private TestDatabase _database = null!;
    private SqlConnection _admin = null!;

    public async Task InitializeAsync()
    {
        _database = await fixture.CreateDatabaseAsync();
        _admin = new SqlConnection(_database.Admin);
        await _admin.OpenAsync();
        await using var mode = TenantRlsInterceptor.SetTenantCommand(_admin, string.Empty, "admin");
        await mode.ExecuteNonQueryAsync();
        await RowFactory.DisableConstraintsAsync(_admin);
        await RowFactory.InsertAsync(_admin, "employees", new Dictionary<string, object?>
        {
            ["id"] = _employee, ["tenant_id"] = _tenant, ["legal_entity_id"] = _company.Id, ["user_id"] = _user, ["first_name"] = "Nimal",
            ["last_name"] = "Perera", ["employment_status_id"] = 1, ["is_deleted"] = false, ["hire_date"] = new DateTime(2020, 1, 1),
        });

        await using var db = Db(_tenant);
        var repository = new EfShiftRepository(db);
        repository.Add(new Shift { Id = _shift, TenantId = _tenant, LegalEntityId = _company.Id, Name = "Morning", CreatedByUserId = _user });
        repository.Add(new ShiftTime { Id = Guid.NewGuid(), TenantId = _tenant, ShiftId = _shift, EffectiveFrom = new(2026, 12, 1), Start = new(6, 0), End = new(14, 0) });
        await repository.SaveChangesAsync(default);
    }

    public async Task DisposeAsync() => await _admin.DisposeAsync();

    private ApplicationDbContext Db(Guid tenant)
    {
        var context = new TenantContextAccessor();
        context.Resolve(new TenantRegistryEntry(tenant, "t", TenantStatus.Active, null));
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(_database.App, o => o.EnableRetryOnFailure())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new TenantRlsInterceptor(context))
            .Options;
        var clock = new SystemDateTimeProvider();
        return new ApplicationDbContext(
            options, new AuditableEntityInterceptor(new AnonymousCurrentUser(), clock), new SoftDeleteInterceptor(clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()), context);
    }

    private (ShiftAssignmentService Service, ShiftDayService Days, IShiftAccess Access, ShiftCompany Company) Build(ApplicationDbContext db)
    {
        var user = Fake.Create<ICurrentUser>(("get_IsAuthenticated", true), ("get_TenantId", _tenant), ("get_UserId", _user));
        var clock = Fake.Create<IDateTimeProvider>(("get_UtcNow", new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero)));
        var events = Fake.Create<ICalendarEventRepository>(("ListHolidayDatesAsync", Task.FromResult<IReadOnlyList<DateOnly>>([])));
        var leaveScope = Fake.Create<ILeaveVisibilityScopeProvider>(("ResolveForCurrentUserAsync",
            Task.FromResult(new LeaveVisibilityScopeResolution(null, LeaveVisibilityScopeFailure.NoLeaveReadPermission))));
        var bell = Fake.Create<INotificationDispatcher>(("SendTemplatedAsync", Task.CompletedTask));
        var company = new ShiftCompany(_company, new DateOnly(2026, 12, 23), true, null);
        var access = Fake.Create<IShiftAccess>(("ManageAsync", Task.FromResult(Result<ShiftCompany>.Success(company))));

        var shifts = new EfShiftRepository(db);
        var reader = new ShiftScheduleReader(user, new EfEmployeeWorkScheduleRepository(db), shifts);
        var writer = new ShiftChangeWriter(user, new UnitOfWork(db), shifts, bell, clock);
        return (
            new ShiftAssignmentService(
                user, shifts, reader,
                new ShiftCalendarReader(user, events, Fake.Create<ILeaveRequestReadRepository>(), leaveScope), writer, clock),
            new ShiftDayService(user, shifts, reader, writer, clock), access, company);
    }

    private AssignShiftCommand Command(string version, DateOnly? to, params ShiftDayEdit[] days) =>
        new(_company.Id, _shift, [1, 2, 3, 4, 5], Mon, to, [new ShiftAssignmentRow(_employee, version, true, days)]);

    private async Task<string> VersionAsync()
    {
        await using var db = Db(_tenant);
        var (service, _, _, company) = Build(db);
        return (await service.PreviewAsync(company, Command("", null), [_employee], default)).Value!.Rows.Single().Version;
    }

    private async Task<ShiftAssignmentResponse> AssignAsync(string version, DateOnly? to, params ShiftDayEdit[] days)
    {
        await using var db = Db(_tenant);
        var (service, _, _, company) = Build(db);
        var command = Command(version, to, days);
        var result = await service.SaveAsync(company, command, command.Employees, default);
        Assert.True(result.IsSuccess, result.Error);
        return result.Value!;
    }

    /// <summary>Answers the listed members and fails on any other call.</summary>
    private class Fake : DispatchProxy
    {
        private Dictionary<string, object?> _answers = [];

        public static T Create<T>(params (string Member, object? Answer)[] answers) where T : class
        {
            var proxy = Create<T, Fake>();
            ((Fake)(object)proxy)._answers = answers.ToDictionary(a => a.Member, a => a.Answer);
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            _answers.TryGetValue(targetMethod!.Name, out var answer) ? answer : throw new NotSupportedException(targetMethod.Name);
    }

    [Fact]
    public async Task ReassigningOverADayChange_ReplacesItInOneSave()
    {
        Assert.True((await AssignAsync(await VersionAsync(), null, new ShiftDayEdit(Mon, null))).Saved);
        // Removes the one-day change of that date and adds another: the unique index allows one per date.
        Assert.True((await AssignAsync(await VersionAsync(), null, new ShiftDayEdit(Mon, _shift))).Saved);
        // Splits: a temporary shift inside the first one.
        Assert.True((await AssignAsync(await VersionAsync(), Mon.AddDays(20), new ShiftDayEdit(Mon.AddDays(1), null))).Saved);

        await using var db = Db(_tenant);
        var overrides = await new EfShiftRepository(db).ListOverridesAsync(_tenant, [_employee], DateOnly.MaxValue, default);
        Assert.Equal(2, overrides.Count);
        Assert.Single(await db.EmployeeWorkSchedules.ToListAsync());
        Assert.Equal(6, await db.ShiftAssignmentChanges.CountAsync());
    }

    [Fact]
    public async Task TwoSavesFromTheSameReview_OnlyTheFirstWins()
    {
        var version = await VersionAsync();

        var results = await Task.WhenAll(AssignAsync(version, null), AssignAsync(version, null));

        Assert.Single(results, r => r.Saved);
        Assert.Equal([_employee], results.Single(r => !r.Saved).StaleEmployeeIds);
        await using var db = Db(_tenant);
        Assert.Single(await db.EmployeeWorkSchedules.ToListAsync());
    }

    [Fact]
    public async Task DayChange_AndEveryRepositoryRead_WorkOnSqlServer()
    {
        await using var db = Db(_tenant);
        var (_, days, access, _) = Build(db);
        Assert.True((await days.ChangeAsync(access, _company.Id, _employee, Mon, new ShiftDayEdit(Mon, _shift), default)).IsSuccess);

        var repository = new EfShiftRepository(db);
        var person = Assert.Single(await repository.ListPeopleAsync(_tenant, _company.Id, null, default));
        Assert.Equal("Nimal Perera", person.Name);
        Assert.Single((await repository.ListEmployeesOnShiftsAsync(_tenant, [_shift], Mon, default))[_shift]);
        Assert.Empty((await repository.ListEmployeesOnShiftsAsync(_tenant, [_shift], Mon.AddDays(1), default))[_shift]);
        Assert.True(await repository.IsOnShiftAsync(_tenant, _employee, Mon, default));
        Assert.False(await repository.IsOnShiftAsync(_tenant, _employee, Mon.AddDays(1), default));
        Assert.Equal("Nimal Perera", Assert.Single(await repository.ListChangesAsync(_tenant, _employee, 10, default)).ChangedBy);
        Assert.Equal(new TimeOnly(6, 0), Assert.Single(await repository.ListAsync(_tenant, _company.Id, default)).On(Mon).Start);

        Assert.True((await days.ChangeAsync(access, _company.Id, _employee, Mon, null, default)).IsSuccess);
        Assert.False(await repository.IsOnShiftAsync(_tenant, _employee, Mon, default));
    }

    [Fact]
    public async Task AnotherTenant_SeesNoShifts_EvenWithoutAFilter()
    {
        await AssignAsync(await VersionAsync(), null, new ShiftDayEdit(Mon, null));

        await using var other = Db(Guid.NewGuid());
        Assert.Empty(await other.Shifts.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await other.ShiftTimes.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await other.EmployeeShiftOverrides.IgnoreQueryFilters().ToListAsync());
        Assert.Empty(await other.ShiftAssignmentChanges.IgnoreQueryFilters().ToListAsync());
    }
}
