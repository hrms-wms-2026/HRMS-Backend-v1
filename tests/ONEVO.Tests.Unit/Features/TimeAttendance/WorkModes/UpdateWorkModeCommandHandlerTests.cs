using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Commands.UpdateWorkMode;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.OrgStructure.Entities;
using Xunit;
using WorkModeEntity = ONEVO.Domain.Features.TimeAttendance.Entities.WorkMode;

namespace ONEVO.Tests.Unit.Features.TimeAttendance.WorkModes;

public class UpdateWorkModeCommandHandlerTests
{
    private readonly Mock<IWorkModeRepository> _workModes = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Mock<ILegalEntityDefaultsSeeder> _defaults = new();
    private readonly Mock<IClockInExemptionService> _exemptions = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _legalEntityId = Guid.NewGuid();
    private readonly Guid _workModeId = Guid.NewGuid();

    private UpdateWorkModeCommandHandler CreateHandler(bool legalEntityActive = true)
    {
        _currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        _currentUser.SetupGet(x => x.TenantId).Returns(_tenantId);
        _currentUser.SetupGet(x => x.UserId).Returns(Guid.NewGuid());
        _clock.SetupGet(x => x.UtcNow).Returns(DateTimeOffset.UtcNow);
        _workModes.Setup(x => x.GetTrackedByIdAsync(_tenantId, _workModeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkModeEntity
            {
                Id = _workModeId,
                TenantId = _tenantId,
                LegalEntityId = _legalEntityId,
                Name = "Remote",
                IsSystemSeeded = true,
                IsActive = true,
            });
        _legalEntities.Setup(x => x.GetByIdForTenantAsync(_tenantId, _legalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity { Id = _legalEntityId, TenantId = _tenantId, IsActive = legalEntityActive });
        return new UpdateWorkModeCommandHandler(
            _workModes.Object, _currentUser.Object, _clock.Object, _legalEntities.Object, _defaults.Object, _exemptions.Object);
    }

    private UpdateWorkModeCommand Command(bool webEnabled = true)
        => new(_workModeId, "Remote", false, webEnabled, false, false, false, false);

    [Fact]
    public async Task Handle_ValidRequest_EnsuresDefaultClockInPolicyInTheSameSave()
    {
        var calls = new List<string>();
        _defaults.Setup(x => x.AddDefaultClockInPolicyAsync(It.IsAny<LegalEntity>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("policy")).ReturnsAsync(true);
        _workModes.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("save")).ReturnsAsync(1);
        var handler = CreateHandler();

        var result = await handler.Handle(Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.WebEnabled);
        _defaults.Verify(x => x.AddDefaultClockInPolicyAsync(
            It.Is<LegalEntity>(le => le.Id == _legalEntityId), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { "policy", "save" }, calls);
    }

    [Fact]
    public async Task Handle_InactiveLegalEntity_SavesWorkModeWithoutAddingPolicy()
    {
        var handler = CreateHandler(legalEntityActive: false);

        var result = await handler.Handle(Command(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        _defaults.Verify(x => x.AddDefaultClockInPolicyAsync(It.IsAny<LegalEntity>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        _workModes.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WorkModeNotFound_DoesNotTouchClockInPolicy()
    {
        var handler = CreateHandler();

        var result = await handler.Handle(
            new UpdateWorkModeCommand(Guid.NewGuid(), "Remote", false, true, false, false, false, false), CancellationToken.None);

        Assert.Equal(404, result.StatusCode);
        _defaults.Verify(x => x.AddDefaultClockInPolicyAsync(It.IsAny<LegalEntity>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, true, 0)]
    [InlineData(null, true, 0)] // an older client that doesn't send the setting must not change it
    public async Task Handle_ClockInRequired_AppliesToEmployeesOnlyWhenItChanges(bool? requested, bool expected, int applied)
    {
        var handler = CreateHandler();

        var result = await handler.Handle(Command() with { ClockInRequired = requested }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(expected, result.Value!.ClockInRequired);
        _exemptions.Verify(x => x.ApplyToWorkModeEmployeesAsync(
            It.IsAny<WorkModeEntity>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Exactly(applied));
    }
}
