using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Entitlement.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Entitlement;

public sealed class LeaveCreditRefresherTests
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<ILeaveCreditService> _credits = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    public LeaveCreditRefresherTests()
    {
        _clock.SetupGet(x => x.Today).Returns(new DateOnly(2026, 12, 4));
    }

    [Fact]
    public async Task Without_employee_ids_credits_every_active_employee_as_of_today()
    {
        var a = Employee();
        var b = Employee();
        _employees.Setup(x => x.ListActiveByLegalEntityAsync(_tenantId, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([a, b]);
        var actor = Guid.NewGuid();

        await Create().RefreshAsync(_tenantId, null, actor, default);

        _credits.Verify(x => x.CreditAsync(_tenantId,
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(a.Id) && ids.Contains(b.Id)),
            2026, new DateOnly(2026, 12, 4), false, actor, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task With_employee_ids_credits_only_those_employees()
    {
        var id = Guid.NewGuid();

        await Create().RefreshAsync(_tenantId, [id], null, default);

        _credits.Verify(x => x.CreditAsync(_tenantId,
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == id),
            2026, new DateOnly(2026, 12, 4), false, null, It.IsAny<CancellationToken>()), Times.Once);
        _employees.Verify(x => x.ListActiveByLegalEntityAsync(
            It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Crediting_failure_is_logged_not_thrown()
    {
        _credits.Setup(x => x.CreditAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<int>(),
                It.IsAny<DateOnly>(), It.IsAny<bool>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var act = () => Create().RefreshAsync(_tenantId, [Guid.NewGuid()], null, default);

        await act.Should().NotThrowAsync();
    }

    private LeaveCreditRefresher Create() =>
        new(_employees.Object, _credits.Object, _clock.Object, NullLogger<LeaveCreditRefresher>.Instance);

    private Employee Employee() => new()
    {
        Id = Guid.NewGuid(), TenantId = _tenantId, EmployeeNumber = "E", FirstName = "A", LastName = "B",
        Email = "a@test.dev", HireDate = new DateOnly(2025, 1, 1)
    };
}
