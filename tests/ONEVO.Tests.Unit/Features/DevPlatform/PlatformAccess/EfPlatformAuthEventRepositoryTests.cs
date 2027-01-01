using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using ONEVO.Infrastructure.ExternalServices.Messaging;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.DevPlatform.PlatformAccess;
using ONEVO.Tests.Unit.Features.Auth;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.PlatformAccess;

/// <summary>Filter, order and paging of the sign-in events list, on SQLite in memory.</summary>
public sealed class EfPlatformAuthEventRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly SqliteConnection _connection = new("Data Source=:memory:;Foreign Keys=False");
    private readonly ApplicationDbContext _db;
    private readonly EfPlatformAuthEventRepository _sut;

    private readonly PlatformUser _anna = new() { Id = Guid.NewGuid(), Email = "anna@example.test", FullName = "Anna Silva" };
    private readonly PlatformUser _omar = new() { Id = Guid.NewGuid(), Email = "omar@example.test", FullName = "Omar Khan" };
    private readonly PlatformAuthEvent _annaIn;
    private readonly PlatformAuthEvent _annaFailed;
    private readonly PlatformAuthEvent _omarIn;
    private readonly PlatformAuthEvent _nobodyFailed;

    public EfPlatformAuthEventRepositoryTests()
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
        _sut = new EfPlatformAuthEventRepository(_db);

        _annaIn = NewEvent(_anna.Id, PlatformAuthEvent.LoginSucceeded, "10.0.0.1", "Firefox", Noon.AddHours(-1));
        _annaFailed = NewEvent(_anna.Id, PlatformAuthEvent.LoginFailed, "10.0.0.1", "Firefox", Noon.AddHours(-2));
        _omarIn = NewEvent(_omar.Id, PlatformAuthEvent.LoginSucceeded, "10.0.0.2", "Chrome", Noon.AddDays(-3));
        _nobodyFailed = NewEvent(null, PlatformAuthEvent.LoginFailed, "203.0.113.9", "curl/8", Noon.AddDays(-4));
        _db.AddRange(_anna, _omar, _annaIn, _annaFailed, _omarIn, _nobodyFailed);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task ListAsync_WithoutFilters_ReturnsOnePage_NewestFirst_WithTheFullCount()
    {
        var first = await _sut.ListAsync(new PlatformAuthEventFilter(), 1, 3);
        var second = await _sut.ListAsync(new PlatformAuthEventFilter(), 2, 3);

        first.Total.Should().Be(4);
        first.Items.Select(e => e.Id).Should().Equal(_annaIn.Id, _annaFailed.Id, _omarIn.Id);
        second.Items.Select(e => e.Id).Should().Equal(_nobodyFailed.Id);
    }

    [Theory]
    [InlineData("anna@example", 2)]
    [InlineData("Khan", 1)]
    [InlineData("kHaN", 1)]
    [InlineData("CURL", 1)]
    [InlineData("203.0.113", 1)]
    [InlineData("curl", 1)]
    [InlineData("nothing like this", 0)]
    public async Task ListAsync_Search_MatchesNameEmailAddressAndUserAgent(string search, int expected)
    {
        var (items, total) = await _sut.ListAsync(new PlatformAuthEventFilter(Search: search), 1, 25);

        total.Should().Be(expected);
        items.Should().HaveCount(expected);
    }

    [Fact]
    public async Task ListAsync_Search_AcceptsAWholeUserId()
    {
        var (items, _) = await _sut.ListAsync(new PlatformAuthEventFilter(Search: _omar.Id.ToString()), 1, 25);

        items.Select(e => e.Id).Should().Equal(_omarIn.Id);
    }

    [Fact]
    public async Task ListAsync_CombinesTypeAndDates()
    {
        var (items, total) = await _sut.ListAsync(
            new PlatformAuthEventFilter(PlatformAuthEvent.LoginFailed, From: Noon.AddDays(-1), To: Noon), 1, 25);

        total.Should().Be(1);
        items.Select(e => e.Id).Should().Equal(_annaFailed.Id);
    }

    private static PlatformAuthEvent NewEvent(Guid? userId, string type, string ip, string agent, DateTimeOffset at) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        EventType = type,
        SourceIp = ip,
        UserAgent = agent,
        CreatedAt = at,
    };

    private sealed class FixedClock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow => Noon;
        public DateOnly Today => DateOnly.FromDateTime(Noon.UtcDateTime);
    }
}
