using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Commands.UpdateMyNotificationPreference;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.DTOs;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Queries.GetMyNotificationPreference;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.SharedPlatform.Notifications;

public class NotificationPreferenceHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);

    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IUserNotificationPreferenceRepository> _preferences = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _user = Guid.NewGuid();

    public NotificationPreferenceHandlerTests()
    {
        _currentUser.Setup(u => u.IsAuthenticated).Returns(true);
        _currentUser.Setup(u => u.TenantId).Returns(_tenant);
        _currentUser.Setup(u => u.UserId).Returns(_user);
        _clock.Setup(c => c.UtcNow).Returns(Now);
    }

    private GetMyNotificationPreferenceQueryHandler Get() => new(_currentUser.Object, _preferences.Object);

    private UpdateMyNotificationPreferenceCommandHandler Update()
        => new(_currentUser.Object, _preferences.Object, _unitOfWork.Object, _clock.Object);

    [Fact]
    public async Task Get_WithoutASavedRow_ReturnsTheDefaults()
    {
        var result = await Get().Handle(new GetMyNotificationPreferenceQuery(), default);

        result.Value.Should().Be(new NotificationPreferenceResponse("default", true, true));
    }

    [Fact]
    public async Task Update_FirstSave_CreatesTheRowForTheCurrentUser()
    {
        UserNotificationPreference? added = null;
        _preferences.Setup(p => p.AddAsync(It.IsAny<UserNotificationPreference>(), It.IsAny<CancellationToken>()))
            .Callback<UserNotificationPreference, CancellationToken>((p, _) => added = p);

        var result = await Update().Handle(new UpdateMyNotificationPreferenceCommand("bell", false, true), default);

        result.Value.Should().Be(new NotificationPreferenceResponse("bell", false, true));
        added.Should().BeEquivalentTo(new
        {
            TenantId = _tenant, UserId = _user, SoundKey = "bell", SoundEnabled = false, DesktopEnabled = true, UpdatedAt = Now
        });
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Update_ExistingRow_ChangesItInPlace()
    {
        var row = new UserNotificationPreference { Id = Guid.NewGuid(), TenantId = _tenant, UserId = _user };
        _preferences.Setup(p => p.GetTrackedAsync(_tenant, _user, It.IsAny<CancellationToken>())).ReturnsAsync(row);

        await Update().Handle(new UpdateMyNotificationPreferenceCommand("pop", true, false), default);

        row.SoundKey.Should().Be("pop");
        row.DesktopEnabled.Should().BeFalse();
        _preferences.Verify(p => p.AddAsync(It.IsAny<UserNotificationPreference>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_WhenAnotherWindowCreatedTheRowFirst_ReturnsConflict()
    {
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintConflictException(new InvalidOperationException()));

        var result = await Update().Handle(new UpdateMyNotificationPreferenceCommand("pop", true, true), default);

        result.StatusCode.Should().Be(409);
    }

    [Theory]
    [InlineData("default", true)]
    [InlineData("chime", true)]
    [InlineData("pop", true)]
    [InlineData("bell", true)]
    [InlineData("soft", true)]
    [InlineData("Bell", false)]
    [InlineData("../evil", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Validator_AcceptsOnlyTheKnownSounds(string? key, bool valid)
        => new UpdateMyNotificationPreferenceCommandValidator()
            .Validate(new UpdateMyNotificationPreferenceCommand(key!, true, true)).IsValid.Should().Be(valid);
}
