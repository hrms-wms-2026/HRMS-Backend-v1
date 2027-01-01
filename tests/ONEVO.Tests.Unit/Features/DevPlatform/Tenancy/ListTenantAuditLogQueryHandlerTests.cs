using FluentAssertions;
using Moq;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenantAuditLog;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Tenancy;

public class ListTenantAuditLogQueryHandlerTests
{
    private readonly Mock<ITenantRepository> _tenants = new();
    private readonly Mock<IAuditLogRepository> _auditLogs = new();
    private readonly Mock<IUserRepository> _users = new();

    private static readonly Guid TenantId = Guid.NewGuid();

    private ListTenantAuditLogQueryHandler BuildSut() =>
        new(_tenants.Object, _auditLogs.Object, _users.Object);

    [Fact]
    public async Task Handle_UnknownTenant_ReturnsNotFound()
    {
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Tenant?)null);

        var sut = BuildSut();
        var result = await sut.Handle(new ListTenantAuditLogQuery(TenantId, 1, 25), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(404);
    }

    [Fact]
    public async Task Handle_ReturnsPagedEntries_WithResolvedUserEmail()
    {
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = TenantId, Name = "Acme", Slug = "acme" });

        var userId = Guid.NewGuid();
        var entry = new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            UserId = userId,
            Action = "tenant.suspended",
            ResourceType = "tenant",
            ResourceId = TenantId,
            IpAddress = "10.0.0.1",
            CreatedAt = new DateTimeOffset(2026, 8, 17, 10, 0, 0, TimeSpan.Zero),
        };
        _auditLogs.Setup(a => a.ListByTenantIdAsync(TenantId, new AuditLogFilter(), 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<AuditLog> { entry }, 1));
        _users.Setup(u => u.GetByIdsAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(userId)), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new User { Id = userId, Email = "jane@acme.test" }]);

        var sut = BuildSut();
        var result = await sut.Handle(new ListTenantAuditLogQuery(TenantId, 1, 25), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.TotalCount.Should().Be(1);
        result.Value.Items.Should().ContainSingle();
        result.Value.Items[0].UserEmail.Should().Be("jane@acme.test");
        result.Value.Items[0].Action.Should().Be("tenant.suspended");
    }

    [Fact]
    public async Task Handle_EntryWithoutUserId_LeavesUserEmailNull()
    {
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = TenantId, Name = "Acme", Slug = "acme" });

        var entry = new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            UserId = null,
            Action = "system.migration",
            ResourceType = "tenant",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _auditLogs.Setup(a => a.ListByTenantIdAsync(TenantId, new AuditLogFilter(), 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<AuditLog> { entry }, 1));

        _users.Setup(u => u.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var sut = BuildSut();
        var result = await sut.Handle(new ListTenantAuditLogQuery(TenantId, 1, 25), CancellationToken.None);

        result.Value!.Items[0].UserEmail.Should().BeNull();
    }

    [Theory]
    [InlineData(0, 25, 1, 25)]
    [InlineData(-1, 25, 1, 25)]
    [InlineData(1, 0, 1, 1)]
    [InlineData(1, -5, 1, 1)]
    [InlineData(1, 100000, 1, 100)]
    [InlineData(int.MaxValue, 100, int.MaxValue / 100, 100)]
    public async Task Handle_ClampsPageAndPageSize(int page, int pageSize, int expectedPage, int expectedPageSize)
    {
        ArrangeEntries([]);

        var result = await BuildSut().Handle(
            new ListTenantAuditLogQuery(TenantId, page, pageSize), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Page.Should().Be(expectedPage);
        result.Value.PageSize.Should().Be(expectedPageSize);
        _auditLogs.Verify(a => a.ListByTenantIdAsync(
            TenantId, It.IsAny<AuditLogFilter>(), expectedPage, expectedPageSize, It.IsAny<CancellationToken>()), Times.Once);
        ((long)(expectedPage - 1) * expectedPageSize).Should().BeLessThanOrEqualTo(int.MaxValue);
    }

    [Fact]
    public async Task Handle_ManyEntries_LooksUpUsersInOneCall()
    {
        var jane = Guid.NewGuid();
        var omar = Guid.NewGuid();
        ArrangeEntries(Enumerable.Range(0, 20).Select(i => new AuditLog
        {
            Id = Guid.NewGuid(),
            TenantId = TenantId,
            UserId = i % 2 == 0 ? jane : omar,
            Action = "a",
            ResourceType = "tenant",
        }).ToList());

        var result = await BuildSut().Handle(new ListTenantAuditLogQuery(TenantId, 1, 25), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _users.Verify(u => u.GetByIdsAsync(
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), It.IsAny<CancellationToken>()), Times.Once);
        _users.Verify(u => u.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_PassesTrimmedFilters_AndTreatsBlankSearchAsNoFilter()
    {
        ArrangeEntries([]);
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        await BuildSut().Handle(new ListTenantAuditLogQuery(TenantId, 1, 25, " task ", from, from.AddDays(1)), CancellationToken.None);
        await BuildSut().Handle(new ListTenantAuditLogQuery(TenantId, 1, 25, "  "), CancellationToken.None);

        _auditLogs.Verify(a => a.ListByTenantIdAsync(
            TenantId, new AuditLogFilter("task", from, from.AddDays(1)), 1, 25, It.IsAny<CancellationToken>()), Times.Once);
        _auditLogs.Verify(a => a.ListByTenantIdAsync(
            TenantId, new AuditLogFilter(), 1, 25, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_RejectsAnInvertedRange_AndAVeryLongSearch()
    {
        ArrangeEntries([]);
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        var range = await BuildSut().Handle(
            new ListTenantAuditLogQuery(TenantId, 1, 25, From: from, To: from.AddDays(-1)), CancellationToken.None);
        var search = await BuildSut().Handle(
            new ListTenantAuditLogQuery(TenantId, 1, 25, new string('a', 201)), CancellationToken.None);

        range.StatusCode.Should().Be(400);
        search.StatusCode.Should().Be(400);
    }

    [Fact]
    public void Response_LeavesOutTheRecordedValues()
    {
        typeof(ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Responses.TenantAuditLogEntryResponse)
            .GetProperties().Select(p => p.Name)
            .Should().NotContain(name => name.Contains("Values") || name.Contains("Json"));
    }

    private void ArrangeEntries(List<AuditLog> entries)
    {
        _tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = TenantId, Name = "Acme", Slug = "acme" });
        _auditLogs.Setup(a => a.ListByTenantIdAsync(
                TenantId, It.IsAny<AuditLogFilter>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((entries, entries.Count));
        _users.Setup(u => u.GetByIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
    }
}
