using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Subscription.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenants;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;

namespace ONEVO.Tests.Unit.Features.DevPlatform.Tenancy;

public sealed class ListTenantsQueryHandlerTests
{
    [Fact]
    public async Task Handle_AddsSeatUsageToEveryTenant_WithOneCallForThePage()
    {
        var withSeats = new Tenant { Id = Guid.NewGuid(), Name = "Acme", Slug = "acme" };
        var withoutSeats = new Tenant { Id = Guid.NewGuid(), Name = "Beta", Slug = "beta" };
        var tenants = new Mock<ITenantRepository>();
        tenants.Setup(r => r.ListAsync(null, null, 0, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync([withSeats, withoutSeats]);
        tenants.Setup(r => r.CountAsync(null, null, It.IsAny<CancellationToken>())).ReturnsAsync(2);
        var subscriptions = new Mock<ITenantSubscriptionRepository>();
        subscriptions.Setup(r => r.GetTestTenantIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<Guid>());
        var seats = new Mock<ISeatEntitlementService>(MockBehavior.Strict);
        seats.Setup(s => s.GetUsageAsync(
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { withSeats.Id, withoutSeats.Id })),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, SeatUsage>
            {
                [withSeats.Id] = new(12, 20),
                [withoutSeats.Id] = new(3, null),
            });

        var result = await new ListTenantsQueryHandler(tenants.Object, subscriptions.Object, seats.Object)
            .Handle(new ListTenantsQuery(null, null, null, 1, 25), CancellationToken.None);

        result.Value!.Items.Select(i => (i.EmployeeCount, i.IncludedSeats))
            .Should().Equal((12, (int?)20), (3, null));
        seats.Verify(s => s.GetUsageAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
