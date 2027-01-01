using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Auth;

/// <summary>Tenant scope, filters, order and paging of a tenant's audit log, on SQLite in memory.</summary>
public sealed class EfAuditLogRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid OtherTenantId = Guid.NewGuid();

    private readonly SqliteConnection _connection = new("Data Source=:memory:;Foreign Keys=False");
    private readonly ApplicationDbContext _db;
    private readonly EfAuditLogRepository _sut;

    private readonly User _jane = new() { Id = Guid.NewGuid(), TenantId = TenantId, Email = "jane@acme.test" };
    private readonly AuditLog _taskUpdated;
    private readonly AuditLog _roleCreated;
    private readonly AuditLog _systemRow;

    public EfAuditLogRepositoryTests()
    {
        _connection.Open();
        var clock = new FixedClock();
        _db = new SqliteTestApplicationDbContext(
            new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_connection).UseSnakeCaseNamingConvention().Options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), clock),
            new SoftDeleteInterceptor(clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            new TenantContextAccessor());
        _db.Database.EnsureCreated();
        _sut = new EfAuditLogRepository(_db);

        _taskUpdated = NewRow(TenantId, _jane.Id, "task.updated", "task", "10.0.0.1", Noon.AddHours(-1));
        _roleCreated = NewRow(TenantId, _jane.Id, "role.created", "role", "10.0.0.1", Noon.AddDays(-2));
        _systemRow = NewRow(TenantId, null, "retention.purged", "snapshot", null, Noon.AddDays(-3));
        var otherTenantRow = NewRow(OtherTenantId, _jane.Id, "task.updated", "task", "10.0.0.1", Noon);
        _db.AddRange(_jane, _taskUpdated, _roleCreated, _systemRow, otherTenantRow);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task ListByTenantIdAsync_ReturnsOnlyThatTenant_NewestFirst_InPages()
    {
        var first = await _sut.ListByTenantIdAsync(TenantId, new AuditLogFilter(), 1, 2);
        var second = await _sut.ListByTenantIdAsync(TenantId, new AuditLogFilter(), 2, 2);

        first.Total.Should().Be(3);
        first.Items.Select(a => a.Id).Should().Equal(_taskUpdated.Id, _roleCreated.Id);
        second.Items.Select(a => a.Id).Should().Equal(_systemRow.Id);
    }

    [Theory]
    [InlineData("task.", 1)]
    [InlineData("snapshot", 1)]
    [InlineData("jane@", 2)]
    [InlineData("JANE@", 2)]
    [InlineData("Task.", 1)]
    [InlineData("10.0.0", 2)]
    [InlineData("nothing like this", 0)]
    public async Task ListByTenantIdAsync_Search_MatchesActionResourceEmailAndAddress(string search, int expected)
    {
        var (items, total) = await _sut.ListByTenantIdAsync(TenantId, new AuditLogFilter(search), 1, 25);

        total.Should().Be(expected);
        items.Should().OnlyContain(a => a.TenantId == TenantId).And.HaveCount(expected);
    }

    [Fact]
    public async Task ListByTenantIdAsync_Search_AcceptsAWholeUserOrResourceId()
    {
        var byUser = await _sut.ListByTenantIdAsync(TenantId, new AuditLogFilter(_jane.Id.ToString()), 1, 25);
        var byResource = await _sut.ListByTenantIdAsync(TenantId, new AuditLogFilter(_systemRow.ResourceId.ToString()), 1, 25);

        byUser.Total.Should().Be(2);
        byResource.Items.Select(a => a.Id).Should().Equal(_systemRow.Id);
    }

    [Fact]
    public async Task ListByTenantIdAsync_KeepsRowsInsideTheDates()
    {
        var (items, _) = await _sut.ListByTenantIdAsync(
            TenantId, new AuditLogFilter(From: Noon.AddDays(-2), To: Noon.AddDays(-1)), 1, 25);

        items.Select(a => a.Id).Should().Equal(_roleCreated.Id);
    }

    private static AuditLog NewRow(Guid tenantId, Guid? userId, string action, string type, string? ip, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        UserId = userId,
        Action = action,
        ResourceType = type,
        ResourceId = Guid.NewGuid(),
        IpAddress = ip,
        CreatedAt = at,
    };

    private sealed class FixedClock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow => Noon;
        public DateOnly Today => DateOnly.FromDateTime(Noon.UtcDateTime);
    }
}
