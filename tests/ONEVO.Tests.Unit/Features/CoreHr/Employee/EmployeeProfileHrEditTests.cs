using Moq;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Commands.AddEmergencyContact;
using ONEVO.Application.Features.CoreHr.Employee.Commands.DeleteEmergencyContact;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdateBankDetails;
using ONEVO.Application.Features.CoreHr.Employee.Commands.UpdatePersonalInformation;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Offboarding.ServiceInterfaces;
using ONEVO.Infrastructure.Services.CoreHr;
using Xunit;
using CommonEmployeeRepo = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;
using EmployeeEntity = ONEVO.Domain.Features.CoreHr.Entities.Employee;
using FeatureEmployeeRepo = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.CoreHr.Employee;

/// <summary>
/// HR editing another employee's profile (/employees/{id}/personal-information, emergency
/// contacts, payroll): the commands carry the target EmployeeId and go through
/// IEmployeeProfileEditGuard instead of resolving the caller's own record.
/// </summary>
public class EmployeeProfileHrEditTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid TargetId = Guid.NewGuid();

    private static Mock<ICurrentUser> User(params string[] permissions)
    {
        var mock = new Mock<ICurrentUser>();
        mock.SetupGet(c => c.IsAuthenticated).Returns(true);
        mock.SetupGet(c => c.TenantId).Returns(TenantId);
        mock.SetupGet(c => c.UserId).Returns(Guid.NewGuid());
        mock.Setup(c => c.HasPermission(It.IsAny<string>())).Returns<string>(p => permissions.Contains(p));
        return mock;
    }

    private static Mock<IEmployeeProfileEditGuard> AllowingGuard()
    {
        var guard = new Mock<IEmployeeProfileEditGuard>();
        guard.Setup(g => g.EnsureCanEditAsync(TenantId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Result?)null);
        return guard;
    }

    private static UpdatePersonalInformationCommand PersonalInfo(Guid? employeeId) =>
        new("Jane", "Doe", "555-1111", null, null, null, "Asia/Colombo", [], "1", employeeId);

    private static UpdateBankDetailsCommand Bank(Guid? employeeId) =>
        new("Bank", "Branch", "Jane Doe", "123456789", "savings", null, employeeId);

    [Fact]
    public async Task PersonalInfo_UpdatesTargetEmployee_NotTheCaller()
    {
        var tracked = new EmployeeEntity { Id = TargetId, TenantId = TenantId, FirstName = "Old" };
        var commonRepo = new Mock<CommonEmployeeRepo>();
        var featureRepo = new Mock<FeatureEmployeeRepo>();
        featureRepo.Setup(r => r.GetTrackedByIdAsync(TenantId, TargetId, It.IsAny<CancellationToken>())).ReturnsAsync(tracked);
        var profileRepo = new Mock<IEmployeeProfileRepository>();

        var handler = new UpdatePersonalInformationCommandHandler(
            commonRepo.Object, featureRepo.Object, profileRepo.Object, User(PermissionCatalog.Employees.Write).Object,
            AllowingGuard().Object);

        var result = await handler.Handle(PersonalInfo(TargetId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal("Jane", tracked.FirstName);
        featureRepo.Verify(r => r.SetExpectedVersion(tracked, "1"), Times.Once);
        profileRepo.Verify(r => r.ReplaceAddresses(TenantId, TargetId, It.IsAny<IReadOnlyList<ONEVO.Domain.Features.CoreHr.Entities.EmployeeAddress>>()), Times.Once);
        commonRepo.Verify(r => r.GetByUserIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PersonalInfo_ReturnsGuardFailure_AndSavesNothing()
    {
        var guard = new Mock<IEmployeeProfileEditGuard>();
        guard.Setup(g => g.EnsureCanEditAsync(TenantId, TargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Conflict("read-only after offboarding"));
        var profileRepo = new Mock<IEmployeeProfileRepository>();

        var handler = new UpdatePersonalInformationCommandHandler(
            new Mock<CommonEmployeeRepo>().Object, new Mock<FeatureEmployeeRepo>().Object, profileRepo.Object,
            User(PermissionCatalog.Employees.Write).Object, guard.Object);

        var result = await handler.Handle(PersonalInfo(TargetId), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(409, result.StatusCode);
        profileRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PersonalInfo_TargetedEditWithoutGuard_FailsClosed()
    {
        var handler = new UpdatePersonalInformationCommandHandler(
            new Mock<CommonEmployeeRepo>().Object, new Mock<FeatureEmployeeRepo>().Object,
            new Mock<IEmployeeProfileRepository>().Object, User(PermissionCatalog.Employees.Write).Object);

        var result = await handler.Handle(PersonalInfo(TargetId), CancellationToken.None);

        Assert.Equal(403, result.StatusCode);
    }

    [Fact]
    public async Task EmergencyContact_Add_AttachesToTargetEmployee()
    {
        var profileRepo = new Mock<IEmployeeProfileRepository>();
        var handler = new AddEmergencyContactCommandHandler(
            new Mock<CommonEmployeeRepo>().Object, profileRepo.Object, User(PermissionCatalog.Employees.Write).Object,
            AllowingGuard().Object);

        var result = await handler.Handle(
            new AddEmergencyContactCommand("Sam", "brother", "555-2222", null, true, TargetId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        profileRepo.Verify(r => r.AddEmergencyContactAsync(
            It.Is<ONEVO.Domain.Features.CoreHr.Entities.EmployeeEmergencyContact>(c => c.EmployeeId == TargetId),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task EmergencyContact_Delete_LooksUpContactUnderTargetEmployee()
    {
        var contactId = Guid.NewGuid();
        var profileRepo = new Mock<IEmployeeProfileRepository>();
        profileRepo.Setup(r => r.GetEmergencyContactAsync(TenantId, TargetId, contactId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.EmployeeEmergencyContact { Id = contactId, EmployeeId = TargetId });

        var handler = new DeleteEmergencyContactCommandHandler(
            new Mock<CommonEmployeeRepo>().Object, profileRepo.Object, User(PermissionCatalog.Employees.Write).Object,
            AllowingGuard().Object);

        var result = await handler.Handle(new DeleteEmergencyContactCommand(contactId, TargetId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        profileRepo.Verify(r => r.RemoveEmergencyContact(It.Is<ONEVO.Domain.Features.CoreHr.Entities.EmployeeEmergencyContact>(c => c.Id == contactId)), Times.Once);
    }

    [Fact]
    public async Task Bank_HrEdit_RequiresReadSensitive()
    {
        var profileRepo = new Mock<IEmployeeProfileRepository>();
        var handler = new UpdateBankDetailsCommandHandler(
            new Mock<CommonEmployeeRepo>().Object, profileRepo.Object, new Mock<IEncryptionService>().Object,
            User(PermissionCatalog.Employees.Write).Object, AllowingGuard().Object);

        var result = await handler.Handle(Bank(TargetId), CancellationToken.None);

        Assert.Equal(403, result.StatusCode);
        profileRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Bank_HrEdit_WithWriteAndReadSensitive_SavesForTarget()
    {
        var profileRepo = new Mock<IEmployeeProfileRepository>();
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(e => e.Encrypt(It.IsAny<string>())).Returns("enc");

        var auditLogs = new Mock<ONEVO.Application.Features.Auth.Login.RepositoryInterfaces.IAuditLogRepository>();

        var handler = new UpdateBankDetailsCommandHandler(
            new Mock<CommonEmployeeRepo>().Object, profileRepo.Object, encryption.Object,
            User(PermissionCatalog.Employees.Write, PermissionCatalog.Employees.ReadSensitive).Object, AllowingGuard().Object,
            auditLogs.Object);

        var result = await handler.Handle(Bank(TargetId), CancellationToken.None);

        Assert.True(result.IsSuccess);
        auditLogs.Verify(a => a.AddAsync(
            It.Is<ONEVO.Domain.Features.Auth.Entities.AuditLog>(l => l.Action == "employee.bank_details_updated" && l.ResourceId == TargetId),
            It.IsAny<CancellationToken>()), Times.Once);
        profileRepo.Verify(r => r.AddBankDetailAsync(
            It.Is<ONEVO.Domain.Features.CoreHr.Entities.EmployeeBankDetail>(b => b.EmployeeId == TargetId),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Bank_SelfEdit_StillOnlyNeedsWrite()
    {
        var selfId = Guid.NewGuid();
        var commonRepo = new Mock<CommonEmployeeRepo>();
        commonRepo.Setup(r => r.GetByUserIdAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeEntity { Id = selfId, TenantId = TenantId });
        var encryption = new Mock<IEncryptionService>();
        encryption.Setup(e => e.Encrypt(It.IsAny<string>())).Returns("enc");

        var handler = new UpdateBankDetailsCommandHandler(
            commonRepo.Object, new Mock<IEmployeeProfileRepository>().Object, encryption.Object,
            User(PermissionCatalog.Employees.Write).Object);

        var result = await handler.Handle(Bank(null), CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    // ── EmployeeProfileEditGuard ──────────────────────────────────────────────

    private static EmployeeProfileEditGuard Guard(
        Mock<ICurrentUser> user,
        EmployeeEntity? employee,
        Result? scopeResult = null,
        Result? lockResult = null)
    {
        var repo = new Mock<FeatureEmployeeRepo>();
        repo.Setup(r => r.GetByIdAsync(TenantId, TargetId, It.IsAny<CancellationToken>())).ReturnsAsync(employee);
        var scope = new Mock<IEmployeeManageScopeGuard>();
        scope.Setup(s => s.EnsureCanManage(TenantId, TargetId, It.IsAny<CancellationToken>())).ReturnsAsync(scopeResult);
        var lockGuard = new Mock<IEmployeeOffboardingLockGuard>();
        lockGuard.Setup(l => l.EnsureMutable(TenantId, TargetId, It.IsAny<CancellationToken>())).ReturnsAsync(lockResult);
        return new EmployeeProfileEditGuard(user.Object, repo.Object, scope.Object, lockGuard.Object);
    }

    private static EmployeeEntity Target() => new() { Id = TargetId, TenantId = TenantId };

    [Fact]
    public async Task Guard_Forbids_WithoutEmployeesWrite()
    {
        var result = await Guard(User(), Target()).EnsureCanEditAsync(TenantId, TargetId);
        Assert.Equal(403, result?.StatusCode);
    }

    [Fact]
    public async Task Guard_NotFound_WhenEmployeeMissing()
    {
        var result = await Guard(User(PermissionCatalog.Employees.Write), null).EnsureCanEditAsync(TenantId, TargetId);
        Assert.Equal(404, result?.StatusCode);
    }

    [Fact]
    public async Task Guard_Forbids_OutsideManageScope()
    {
        var result = await Guard(User(PermissionCatalog.Employees.Write), Target(), scopeResult: Result.Forbidden("no"))
            .EnsureCanEditAsync(TenantId, TargetId);
        Assert.Equal(403, result?.StatusCode);
    }

    [Fact]
    public async Task Guard_Conflict_WhenOffboardingLocked()
    {
        var result = await Guard(User(PermissionCatalog.Employees.Write), Target(), lockResult: Result.Conflict("locked"))
            .EnsureCanEditAsync(TenantId, TargetId);
        Assert.Equal(409, result?.StatusCode);
    }

    [Fact]
    public async Task Guard_Allows_InScopeMutableEmployeeWithWrite()
    {
        var result = await Guard(User(PermissionCatalog.Employees.Write), Target()).EnsureCanEditAsync(TenantId, TargetId);
        Assert.Null(result);
    }
}
