using FluentAssertions;
using Moq;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.Queries.ListSignInEvents;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.RepositoryInterfaces;
using ONEVO.Domain.Features.DevPlatform.PlatformAccess.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.PlatformAccess;

public class ListSignInEventsQueryHandlerTests
{
    private readonly Mock<IPlatformAuthEventRepository> _authEvents = new();
    private readonly Mock<IPlatformUserRepository> _users = new();

    private ListSignInEventsQueryHandler BuildSut() => new(_authEvents.Object, _users.Object);

    [Fact]
    public async Task Handle_ReturnsThePage_WithTheAdminsNameAndEmail()
    {
        var admin = new PlatformUser { Id = Guid.NewGuid(), Email = "admin@example.test", FullName = "Platform Admin" };
        var known = NewEvent(admin.Id);
        var unknown = NewEvent(null);
        Arrange([known, unknown], total: 60, admin);

        var result = await BuildSut().Handle(new ListSignInEventsQuery(2, 25), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalCount.Should().Be(60);
        result.Value.Page.Should().Be(2);
        result.Value.Items.Select(i => i.Id).Should().Equal(known.Id, unknown.Id);
        result.Value.Items[0].UserEmail.Should().Be("admin@example.test");
        result.Value.Items[0].UserFullName.Should().Be("Platform Admin");
        result.Value.Items[1].UserEmail.Should().BeNull();
    }

    [Fact]
    public async Task Handle_PassesTrimmedFilters_AndTreatsBlankAsNoFilter()
    {
        Arrange([], total: 0);
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(7);

        await BuildSut().Handle(new ListSignInEventsQuery(1, 25, " login_failed ", "  ", from, to), CancellationToken.None);

        _authEvents.Verify(r => r.ListAsync(
            new PlatformAuthEventFilter("login_failed", null, from, to), 1, 25, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0, 25, 1, 25)]
    [InlineData(-3, 0, 1, 1)]
    [InlineData(1, 100000, 1, 100)]
    [InlineData(int.MaxValue, 100, int.MaxValue / 100, 100)]
    public async Task Handle_ClampsPageAndPageSize(int page, int pageSize, int expectedPage, int expectedPageSize)
    {
        Arrange([], total: 0);

        var result = await BuildSut().Handle(new ListSignInEventsQuery(page, pageSize), CancellationToken.None);

        result.Value!.Page.Should().Be(expectedPage);
        result.Value.PageSize.Should().Be(expectedPageSize);
        _authEvents.Verify(r => r.ListAsync(
            It.IsAny<PlatformAuthEventFilter>(), expectedPage, expectedPageSize, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_RejectsARangeThatEndsBeforeItStarts()
    {
        var from = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);

        var result = await BuildSut().Handle(
            new ListSignInEventsQuery(1, 25, From: from, To: from.AddDays(-1)), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Handle_RejectsAVeryLongSearch()
    {
        var result = await BuildSut().Handle(
            new ListSignInEventsQuery(1, 25, Search: new string('a', 201)), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
    }

    private void Arrange(List<PlatformAuthEvent> events, int total, params PlatformUser[] users)
    {
        _authEvents.Setup(r => r.ListAsync(
                It.IsAny<PlatformAuthEventFilter>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((events, total));
        _users.Setup(r => r.ListUsersAsync(It.IsAny<CancellationToken>())).ReturnsAsync(users.ToList());
    }

    private static PlatformAuthEvent NewEvent(Guid? userId) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        EventType = PlatformAuthEvent.LoginFailed,
        CreatedAt = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero),
    };
}
