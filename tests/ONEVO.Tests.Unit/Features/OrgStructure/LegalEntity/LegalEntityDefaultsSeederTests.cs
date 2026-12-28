using FluentAssertions;
using Moq;
using ONEVO.Application.Features.OrgStructure.Services;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Tests.Unit.Fakes;
using Xunit;
using LegalEntityEntity = ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity;

namespace ONEVO.Tests.Unit.Features.OrgStructure.LegalEntity;

public class LegalEntityDefaultsSeederTests
{
    private readonly Mock<IClockInPolicyRepository> _policies = new();

    private LegalEntityDefaultsSeeder BuildSut(params ClockInPolicy[] existing)
    {
        _policies.Setup(r => r.ListByLegalEntityAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        return new LegalEntityDefaultsSeeder(_policies.Object, new FakeDateTimeProvider());
    }

    private static LegalEntityEntity Empty(string country = "LKA") => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        Name = "Acme",
        CountryCode = country,
        StandardWorkingDays = "[]",
        CreatedAt = new DateTimeOffset(2026, 11, 30, 4, 0, 0, TimeSpan.Zero),
    };

    [Fact]
    public void ApplyOfficeDefaults_EmptyEntity_FillsEveryOfficeField()
    {
        var entity = Empty();

        var filled = BuildSut().ApplyOfficeDefaults(entity);

        entity.StandardWorkingDays.Should().Be("[1,2,3,4,5]");
        entity.WorkStartTime.Should().Be(new TimeOnly(9, 0));
        entity.WorkEndTime.Should().Be(new TimeOnly(18, 0));
        entity.BreakDurationMinutes.Should().Be(60);
        entity.Timezone.Should().Be("Asia/Colombo");
        filled.Should().HaveCount(5);
    }

    [Fact]
    public void ApplyOfficeDefaults_ExistingValues_AreNeverOverwritten()
    {
        var entity = Empty();
        entity.StandardWorkingDays = "[1,2,3,4,5,6]";
        entity.WorkStartTime = new TimeOnly(8, 30);
        entity.WorkEndTime = new TimeOnly(17, 0);
        entity.BreakDurationMinutes = 0;
        entity.Timezone = "Asia/Dubai";

        var filled = BuildSut().ApplyOfficeDefaults(entity, requestedTimezone: "Asia/Kolkata");

        filled.Should().BeEmpty();
        entity.StandardWorkingDays.Should().Be("[1,2,3,4,5,6]");
        entity.WorkStartTime.Should().Be(new TimeOnly(8, 30));
        entity.WorkEndTime.Should().Be(new TimeOnly(17, 0));
        entity.BreakDurationMinutes.Should().Be(0);
        entity.Timezone.Should().Be("Asia/Dubai");
    }

    [Fact]
    public void ApplyOfficeDefaults_RequestedTimezone_WinsOverTheCountry()
    {
        var entity = Empty();

        BuildSut().ApplyOfficeDefaults(entity, requestedTimezone: " Asia/Kolkata ");

        entity.Timezone.Should().Be("Asia/Kolkata");
    }

    [Theory]
    [InlineData("USA")]
    [InlineData("XYZ")]
    public void ApplyOfficeDefaults_MultiZoneOrUnknownCountry_LeavesTimezoneEmpty(string country)
    {
        var entity = Empty(country);

        BuildSut().ApplyOfficeDefaults(entity);

        entity.Timezone.Should().BeNull();
        entity.WorkStartTime.Should().Be(new TimeOnly(9, 0));
    }

    [Fact]
    public async Task AddDefaultClockInPolicyAsync_NoFullCompanyPolicy_AddsOneEffectiveFromCreationDate()
    {
        var entity = Empty();
        ClockInPolicy? added = null;
        var sut = BuildSut();
        _policies.Setup(r => r.AddAsync(It.IsAny<ClockInPolicy>(), It.IsAny<CancellationToken>()))
            .Callback<ClockInPolicy, CancellationToken>((p, _) => added = p);

        var result = await sut.AddDefaultClockInPolicyAsync(entity, createdById: null);

        result.Should().BeTrue();
        added.Should().NotBeNull();
        added!.ScopeType.Should().Be(ClockInPolicy.ScopeFullCompany);
        added.CorrectionRequiresApproval.Should().BeTrue();
        added.LateDeductionRules.Should().BeEmpty();
        added.EffectiveFrom.Should().Be(new DateOnly(2026, 11, 30));
        added.EffectiveTo.Should().BeNull();
        added.TenantId.Should().Be(entity.TenantId);
        added.LegalEntityId.Should().Be(entity.Id);
        _policies.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddDefaultClockInPolicyAsync_ActiveFullCompanyPolicyExists_Skips()
    {
        var entity = Empty();
        var sut = BuildSut(new ClockInPolicy { ScopeType = ClockInPolicy.ScopeFullCompany, IsActive = true });

        var result = await sut.AddDefaultClockInPolicyAsync(entity, createdById: null);

        result.Should().BeFalse();
        _policies.Verify(r => r.AddAsync(It.IsAny<ClockInPolicy>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddDefaultClockInPolicyAsync_OnlyDepartmentPolicyExists_StillAddsFullCompany()
    {
        var entity = Empty();
        var sut = BuildSut(new ClockInPolicy { ScopeType = ClockInPolicy.ScopeDepartment, IsActive = true });

        var result = await sut.AddDefaultClockInPolicyAsync(entity, createdById: null);

        result.Should().BeTrue();
    }
}
