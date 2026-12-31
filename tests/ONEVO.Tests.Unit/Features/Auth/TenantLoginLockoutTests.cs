using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.Commands.BaseLogin;
using ONEVO.Application.Features.Auth.Login.Commands.ForcePasswordChange;
using ONEVO.Application.Features.Auth.Login.Commands.ResetPassword;
using ONEVO.Application.Features.Auth.Login.DTOs.Responses;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Login.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;

namespace ONEVO.Tests.Unit.Features.Auth;

/// <summary>SEC-06: how sign-in, forced password change and password reset use the lockout.</summary>
public sealed class TenantLoginLockoutTests
{
    private const string Email = "user@example.com";
    private const string Password = "SubmittedPassword1!";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-31T12:00:00Z");

    private readonly Mock<IBaseLoginCandidateRepository> _candidates = new();
    private readonly Mock<IBaseLoginFixedWorkVerifier> _verifier = new();
    private readonly Mock<ILoginWorkspaceSelectionChallengeRepository> _workspaceChallenges = new();
    private readonly Mock<ILoginContinuationService> _continuation = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Mock<ILoginLockoutRepository> _lockouts = new();
    private readonly Mock<ITenantContextSwitcher> _tenantSwitcher = new();
    private readonly List<string> _calls = [];
    private Guid _activeTenant;

    public TenantLoginLockoutTests()
    {
        _clock.SetupGet(c => c.UtcNow).Returns(Now);
        _tenantSwitcher
            .Setup(s => s.SwitchToTenantAsync(It.IsAny<TenantRegistryEntry>(), It.IsAny<CancellationToken>()))
            .Callback((TenantRegistryEntry tenant, CancellationToken _) => _activeTenant = tenant.TenantId)
            .Returns(Task.CompletedTask);
        _lockouts
            .Setup(l => l.RegisterFailureAsync(It.IsAny<Guid>(), Now, It.IsAny<CancellationToken>()))
            .Callback((Guid user, DateTimeOffset _, CancellationToken _) => _calls.Add($"fail {user} in {_activeTenant}"))
            .Returns(Task.CompletedTask);
        _continuation
            .Setup(c => c.ContinueAsync(It.IsAny<LoginContinuationRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<LoginResponseDto>.Success(new LoginResponseDto("csrf", "hash", Now.AddHours(8))));
    }

    [Fact]
    public async Task WrongPassword_CountsOneFailurePerAccount_EachInItsOwnTenant()
    {
        var (a, b) = (Candidate("a"), Candidate("b"));
        SetUpLogin([a, b], matched: []);

        var result = await LoginAsync();

        result.StatusCode.Should().Be(401);
        _calls.Should().Equal($"fail {a.UserId} in {a.TenantId}", $"fail {b.UserId} in {b.TenantId}");
    }

    [Fact]
    public async Task CorrectPasswordOfALockedAccount_FailsExactlyLikeAWrongPassword()
    {
        var candidate = Candidate("a");
        SetUpLogin([candidate], matched: [candidate]);
        SetUpPass(candidate, passes: false);

        var result = await LoginAsync();

        result.StatusCode.Should().Be(401);
        result.Error.Should().Be("Invalid email or password.");
        _calls.Should().BeEmpty("an attempt during a lock is not counted");
        _continuation.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CorrectPassword_OfAnUnlockedAccount_SignsIn()
    {
        var candidate = Candidate("a");
        SetUpLogin([candidate], matched: [candidate]);
        SetUpPass(candidate, passes: true);

        var result = await LoginAsync();

        result.IsSuccess.Should().BeTrue();
        _lockouts.Verify(l => l.TryPassAsync(candidate.UserId, Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OneOfTwoMatchingAccountsLocked_SignsInToTheOther_WithoutOfferingTheLockedOne()
    {
        var (locked, open) = (Candidate("a"), Candidate("b"));
        SetUpLogin([locked, open], matched: [locked, open]);
        SetUpPass(locked, passes: false);
        SetUpPass(open, passes: true);

        var result = await LoginAsync();

        result.IsSuccess.Should().BeTrue();
        _continuation.Verify(c => c.ContinueAsync(
            It.Is<LoginContinuationRequest>(r => r.UserId == open.UserId && r.TenantId == open.TenantId),
            It.IsAny<CancellationToken>()), Times.Once);
        _workspaceChallenges.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AccountWithAnotherPassword_IsNotCounted_WhenTheSameEmailSignsInElsewhere()
    {
        var (other, mine) = (Candidate("a"), Candidate("b"));
        SetUpLogin([other, mine], matched: [mine]);
        SetUpPass(mine, passes: true);

        await LoginAsync();

        _calls.Should().BeEmpty();
    }

    [Fact]
    public async Task ForcePasswordChange_WrongCurrentPassword_CountsAFailure()
    {
        var user = MustChangeUser();

        var result = await ForceChangeAsync(user, passwordIsRight: false, passes: true);

        result.StatusCode.Should().Be(401);
        _lockouts.Verify(l => l.RegisterFailureAsync(user.Id, Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ForcePasswordChange_LockedAccount_FailsLikeAWrongPassword_AndKeepsThePassword()
    {
        var user = MustChangeUser();

        var result = await ForceChangeAsync(user, passwordIsRight: true, passes: false);

        result.StatusCode.Should().Be(401);
        result.Error.Should().Be("Invalid credentials.");
        user.PasswordHash.Should().Be("old-hash");
    }

    [Fact]
    public async Task ResetPassword_UnlocksTheAccount()
    {
        var user = MustChangeUser();
        user.FailedLoginCount = 5;
        user.LockedUntil = Now.AddMinutes(10);
        var tokens = new Mock<IPasswordResetTokenRepository>();
        tokens.Setup(t => t.TryConsumeResetTokenAsync(It.IsAny<string>(), user.TenantId, Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(user.Id);
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var refreshTokens = new Mock<IRefreshTokenRepository>();
        refreshTokens.Setup(r => r.ListActiveByUserIdAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RefreshToken>());
        var generator = new Mock<ISecureTokenGenerator>();
        generator.Setup(g => g.HashToken(It.IsAny<string>())).Returns("token-hash");
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<Result>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<Result>> work, CancellationToken ct) => work(ct));

        var result = await new ResetPasswordCommandHandler(
            tokens.Object, refreshTokens.Object, users.Object, unitOfWork.Object, generator.Object,
            Hasher(isRight: true).Object, Mock.Of<IPermissionVersionService>(), _clock.Object,
            TenantContext(user.TenantId), Mock.Of<ISessionRepository>())
            .Handle(new ResetPasswordCommand("token", "NewPassword123!"), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        user.FailedLoginCount.Should().Be(0);
        user.LockedUntil.Should().BeNull();
    }

    private static BaseLoginCandidateRow Candidate(string slug) =>
        new(Guid.NewGuid(), Guid.NewGuid(), slug, slug, $"hash-{slug}");

    private void SetUpLogin(BaseLoginCandidateRow[] candidates, BaseLoginCandidateRow[] matched)
    {
        _candidates.Setup(r => r.GetCandidatesAsync(Email, It.IsAny<CancellationToken>())).ReturnsAsync(candidates);
        _verifier.Setup(v => v.VerifyAsync(candidates, Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BaseLoginVerificationOutcome(matched, false));
    }

    /// <summary>Only answers while the account's own tenant is active: RLS hides the row otherwise.</summary>
    private void SetUpPass(BaseLoginCandidateRow candidate, bool passes) =>
        _lockouts.Setup(l => l.TryPassAsync(candidate.UserId, Now, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _activeTenant == candidate.TenantId
                ? passes
                : throw new InvalidOperationException("Wrong tenant context."));

    private Task<Result<BaseLoginResultDto>> LoginAsync() =>
        new BaseLoginCommandHandler(
            _candidates.Object, _verifier.Object, _workspaceChallenges.Object, _continuation.Object,
            _clock.Object, _lockouts.Object, _tenantSwitcher.Object)
        .Handle(new BaseLoginCommand(Email, Password, "127.0.0.1", "test-agent"), CancellationToken.None);

    private static User MustChangeUser() => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        Email = Email,
        PasswordHash = "old-hash",
        IsActive = true,
        MustChangePassword = true
    };

    private Task<Result<LoginResponseDto>> ForceChangeAsync(User user, bool passwordIsRight, bool passes)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByTenantAndEmailAsync(user.TenantId, Email, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _lockouts.Setup(l => l.TryPassAsync(user.Id, Now, It.IsAny<CancellationToken>())).ReturnsAsync(passes);

        return new ForcePasswordChangeCommandHandler(
            users.Object, Mock.Of<IUnitOfWork>(), Hasher(passwordIsRight).Object,
            Mock.Of<IPermissionVersionService>(), _continuation.Object, _clock.Object,
            TenantContext(user.TenantId), Mock.Of<ISessionRepository>(), _lockouts.Object)
            .Handle(new ForcePasswordChangeCommand(Email, Password, "NewPassword123!", "ip", "ua"), CancellationToken.None);
    }

    private static Mock<IPasswordHasher> Hasher(bool isRight)
    {
        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(h => h.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(isRight);
        hasher.Setup(h => h.Hash(It.IsAny<string>())).Returns("new-hash");
        return hasher;
    }

    private static ITenantContext TenantContext(Guid tenantId) => Mock.Of<ITenantContext>(t =>
        t.IsResolved && t.ContextMode == TenantContextMode.Tenant && t.TenantId == tenantId);
}
