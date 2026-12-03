using FluentAssertions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.Commands.BackfillLegalEntityOfficeDefaults;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.Services;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Tests.Unit.Fakes;
using Xunit;
using LegalEntityEntity = ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity;

namespace ONEVO.Tests.Unit.Features.OrgStructure.LegalEntity;

public class BackfillLegalEntityOfficeDefaultsCommandHandlerTests
{
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<ITenantRepository> _tenants = new();
    private readonly Mock<IClockInPolicyRepository> _policies = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IWritableTenantContext> _tenantContext = new();
    private readonly List<ClockInPolicy> _savedPolicies = [];

    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();

    public BackfillLegalEntityOfficeDefaultsCommandHandlerTests()
    {
        _policies.Setup(r => r.ListByLegalEntityAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid tenantId, Guid legalEntityId, bool _, CancellationToken _) =>
                _savedPolicies.Where(p => p.TenantId == tenantId && p.LegalEntityId == legalEntityId).ToList());
        _policies.Setup(r => r.AddAsync(It.IsAny<ClockInPolicy>(), It.IsAny<CancellationToken>()))
            .Callback<ClockInPolicy, CancellationToken>((p, _) => _savedPolicies.Add(p));
        _tenants.Setup(r => r.GetByIdAsync(TenantA, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = TenantA, SettingsJson = "{\"default_timezone\":\"Asia/Kolkata\"}" });
        _tenants.Setup(r => r.GetByIdAsync(TenantB, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tenant { Id = TenantB, SettingsJson = "{}" });
    }

    private BackfillLegalEntityOfficeDefaultsCommandHandler BuildSut(params LegalEntityEntity[] legalEntities)
    {
        _legalEntities.Setup(r => r.ListAllActiveTrackedAsync(It.IsAny<CancellationToken>())).ReturnsAsync(legalEntities);
        var clock = new FakeDateTimeProvider();
        return new BackfillLegalEntityOfficeDefaultsCommandHandler(
            _legalEntities.Object,
            _tenants.Object,
            new LegalEntityDefaultsSeeder(_policies.Object, clock),
            _unitOfWork.Object,
            _tenantContext.Object,
            clock);
    }

    private static LegalEntityEntity Empty(Guid tenantId, bool isPrimary, string country = "LKA") => new()
    {
        Id = Guid.NewGuid(),
        TenantId = tenantId,
        Name = "Company",
        CountryCode = country,
        IsPrimary = isPrimary,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task DryRun_ReportsChanges_ButWritesNothing()
    {
        var primary = Empty(TenantA, isPrimary: true);
        var sut = BuildSut(primary);

        var result = await sut.Handle(new BackfillLegalEntityOfficeDefaultsCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Applied.Should().BeFalse();
        result.Value.LegalEntitiesChanged.Should().Be(1);
        var item = result.Value.Items.Single();
        item.FieldsFilled.Should().Contain(new[] { "WorkStartTime", "WorkEndTime", "BreakDurationMinutes", "Timezone" });
        item.ClockInPolicyAdded.Should().BeTrue();

        primary.WorkStartTime.Should().BeNull();
        primary.Timezone.Should().BeNull();
        _savedPolicies.Should().BeEmpty();
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _tenantContext.Verify(c => c.SetAdminMode(), Times.Once);
    }

    [Fact]
    public async Task Apply_FillsDefaults_UsesWizardTimezoneForPrimary_AndSavesOncePerTenant()
    {
        var primaryA = Empty(TenantA, isPrimary: true);
        var secondA = Empty(TenantA, isPrimary: false, country: "USA");
        var primaryB = Empty(TenantB, isPrimary: true);
        var sut = BuildSut(primaryA, secondA, primaryB);

        var result = await sut.Handle(new BackfillLegalEntityOfficeDefaultsCommand(Apply: true), CancellationToken.None);

        result.Value!.Applied.Should().BeTrue();
        result.Value.LegalEntitiesChanged.Should().Be(3);
        primaryA.Timezone.Should().Be("Asia/Kolkata");          // tenant wizard timezone
        secondA.Timezone.Should().BeNull();                     // multi-zone country, not primary
        result.Value.Items.Single(i => i.LegalEntityId == secondA.Id).TimezoneStillMissing.Should().BeTrue();
        primaryB.Timezone.Should().Be("Asia/Colombo");          // no wizard timezone -> country
        primaryA.WorkStartTime.Should().Be(new TimeOnly(9, 0));
        primaryA.BreakDurationMinutes.Should().Be(60);
        _savedPolicies.Should().HaveCount(3);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Apply_Twice_SecondRunChangesNothing()
    {
        var primary = Empty(TenantA, isPrimary: true);
        var sut = BuildSut(primary);
        await sut.Handle(new BackfillLegalEntityOfficeDefaultsCommand(Apply: true), CancellationToken.None);
        _unitOfWork.Invocations.Clear();

        var second = await sut.Handle(new BackfillLegalEntityOfficeDefaultsCommand(Apply: true), CancellationToken.None);

        second.Value!.LegalEntitiesChanged.Should().Be(0);
        _savedPolicies.Should().HaveCount(1);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Apply_TenantAlreadyConfigured_IsLeftUntouched()
    {
        var configured = Empty(TenantB, isPrimary: true);
        configured.WorkStartTime = new TimeOnly(8, 0);
        configured.WorkEndTime = new TimeOnly(16, 0);
        configured.BreakDurationMinutes = 30;
        configured.Timezone = "Asia/Dubai";
        _savedPolicies.Add(new ClockInPolicy
        {
            TenantId = TenantB, LegalEntityId = configured.Id, ScopeType = ClockInPolicy.ScopeFullCompany, IsActive = true,
        });
        var sut = BuildSut(configured);

        var result = await sut.Handle(new BackfillLegalEntityOfficeDefaultsCommand(Apply: true), CancellationToken.None);

        result.Value!.LegalEntitiesChanged.Should().Be(0);
        configured.WorkStartTime.Should().Be(new TimeOnly(8, 0));
        configured.Timezone.Should().Be("Asia/Dubai");
        _savedPolicies.Should().HaveCount(1);
    }
}
