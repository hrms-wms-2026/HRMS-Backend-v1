using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.Commands.UpdateTenant;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Tenancy;

public sealed class UpdateTenantSlugTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private readonly Mock<IUnitOfWork> _uow = new();

    [Theory]
    [InlineData("admin")]
    [InlineData("API")]
    [InlineData("www")]
    [InlineData("ab")]
    [InlineData("-acme")]
    public async Task ChangingToAReservedOrBadSlug_IsRefused(string slug)
    {
        var tenant = new Tenant { Id = TenantId, Name = "Acme", Slug = "acme" };

        var result = await UpdateAsync(tenant, slug);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        tenant.Slug.Should().Be("acme");
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ChangingToAFreeSlug_IsSaved()
    {
        var tenant = new Tenant { Id = TenantId, Name = "Acme", Slug = "acme" };

        (await UpdateAsync(tenant, "acme-lk")).IsSuccess.Should().BeTrue();

        tenant.Slug.Should().Be("acme-lk");
    }

    /// <summary>The edit form always sends the slug, so an old short slug must not block other edits.</summary>
    [Fact]
    public async Task AnUnchangedOldSlug_DoesNotBlockTheEdit()
    {
        var tenant = new Tenant { Id = TenantId, Name = "Acme", Slug = "ab" };

        (await UpdateAsync(tenant, "ab")).IsSuccess.Should().BeTrue();

        tenant.Name.Should().Be("New name");
    }

    private Task<Result> UpdateAsync(Tenant tenant, string slug)
    {
        var tenants = new Mock<ITenantRepository>();
        tenants.Setup(t => t.GetByIdAsync(TenantId, It.IsAny<CancellationToken>())).ReturnsAsync(tenant);
        var user = new Mock<ICurrentUser>();
        user.Setup(u => u.IsAuthenticated).Returns(true);
        return new UpdateTenantCommandHandler(tenants.Object, user.Object, _uow.Object, Mock.Of<IDateTimeProvider>())
            .Handle(new UpdateTenantCommand(TenantId, Name: "New name", Slug: slug, IndustryProfile: null), CancellationToken.None);
    }
}
