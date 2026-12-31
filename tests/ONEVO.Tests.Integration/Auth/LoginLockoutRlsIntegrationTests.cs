using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Identity.Time;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;
using ONEVO.Tests.Integration.Support;

namespace ONEVO.Tests.Integration.Auth;

/// <summary>
/// SEC-06: the lockout statements on real SQL Server, as crownus_app with row-level security. Requires Docker.
/// </summary>
public sealed class LoginLockoutRlsIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-31T12:00:00Z");

    private readonly SystemDateTimeProvider _clock = new();
    private string _adminConnectionString = null!;
    private Tenant _tenant = null!;
    private Guid _userId;

    public async Task InitializeAsync()
    {
        _adminConnectionString = await SharedSqlServerTemplate.CreateDatabaseAsync();
        _tenant = NewTenant("lockout-a");
        var user = new User
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant.Id,
            Email = "lockout@test.crownus.dev",
            PasswordHash = "irrelevant-hash",
            FirstName = "Lock",
            LastName = "Out",
            IsActive = true
        };
        _userId = user.Id;

        await using var db = AdminContext();
        db.Tenants.Add(_tenant);
        db.Users.Add(user);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task FifthWrongPassword_LocksFor15Minutes_AndLaterOnesDoNotExtendIt()
    {
        await FailAsync(4, Now);
        (await StateAsync()).Should().Be((4, null));

        await FailAsync(1, Now);
        (await StateAsync()).Should().Be((5, Now.AddMinutes(15)));

        await FailAsync(1, Now.AddMinutes(10));
        (await StateAsync()).Should().Be((5, Now.AddMinutes(15)));
        (await PassAsync(Now.AddMinutes(14))).Should().BeFalse();
    }

    [Fact]
    public async Task AfterTheLockExpires_ACorrectPasswordPasses_AndClearsTheCount()
    {
        await FailAsync(5, Now);

        (await PassAsync(Now.AddMinutes(15))).Should().BeTrue();
        (await StateAsync()).Should().Be((0, null));
    }

    [Fact]
    public async Task AfterTheLockExpires_AWrongPasswordStartsANewCount()
    {
        await FailAsync(5, Now);
        await FailAsync(1, Now.AddMinutes(16));

        (await StateAsync()).Should().Be((1, null));
    }

    [Fact]
    public async Task ACorrectPassword_ForgetsEarlierWrongOnes()
    {
        await FailAsync(4, Now);

        (await PassAsync(Now)).Should().BeTrue();
        await FailAsync(1, Now);

        (await StateAsync()).Should().Be((1, null));
    }

    [Fact]
    public async Task ParallelWrongPasswords_AreAllCounted()
    {
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => FailAsync(1, Now)));

        (await StateAsync()).Should().Be((5, Now.AddMinutes(15)));
    }

    [Fact]
    public async Task AnotherTenantsContext_CannotCountAgainstTheUser()
    {
        await using var db = AppContext(NewTenant("lockout-b"));
        await new EfLoginLockoutRepository(db).RegisterFailureAsync(_userId, Now);

        (await StateAsync()).Should().Be((0, null));
    }

    private async Task FailAsync(int times, DateTimeOffset now)
    {
        await using var db = AppContext(_tenant);
        var lockouts = new EfLoginLockoutRepository(db);
        for (var i = 0; i < times; i++)
            await lockouts.RegisterFailureAsync(_userId, now);
    }

    private async Task<bool> PassAsync(DateTimeOffset now)
    {
        await using var db = AppContext(_tenant);
        return await new EfLoginLockoutRepository(db).TryPassAsync(_userId, now);
    }

    private async Task<(int Count, DateTimeOffset? LockedUntil)> StateAsync()
    {
        await using var db = AdminContext();
        var user = await db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == _userId);
        return (user.FailedLoginCount, user.LockedUntil);
    }

    private static Tenant NewTenant(string slug) => new()
    {
        Id = Guid.NewGuid(),
        Name = slug,
        Slug = slug,
        CompanySizeRange = "1-10",
        Status = TenantStatus.Active
    };

    private ApplicationDbContext AppContext(Tenant tenant)
    {
        var tenantContext = new TenantContextAccessor();
        tenantContext.Resolve(new TenantRegistryEntry(tenant.Id, tenant.Slug, tenant.Status, null));
        var connectionString = new SqlConnectionStringBuilder(_adminConnectionString)
        {
            UserID = "crownus_app",
            Password = PrivilegedRoleTestBootstrap.AppRolePassword
        }.ConnectionString;
        return Context(connectionString, tenantContext, new TenantRlsInterceptor(tenantContext));
    }

    private ApplicationDbContext AdminContext() =>
        Context(_adminConnectionString, new TenantContextAccessor(), interceptor: null);

    private ApplicationDbContext Context(
        string connectionString, TenantContextAccessor tenantContext, TenantRlsInterceptor? interceptor)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseTestSqlServer(connectionString)
            .UseSnakeCaseNamingConvention();
        if (interceptor is not null)
            options.AddTestRls(interceptor);
        return new ApplicationDbContext(
            options.Options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), _clock),
            new SoftDeleteInterceptor(_clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            tenantContext);
    }
}
