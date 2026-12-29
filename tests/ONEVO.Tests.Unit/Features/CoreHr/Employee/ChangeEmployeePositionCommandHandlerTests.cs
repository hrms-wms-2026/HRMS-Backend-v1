using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Commands.ChangeEmployeePosition;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Offboarding.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.OutboxHandlers;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.Models;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.DevPlatform.Tenancy.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Tests.Unit.Fakes;
using Xunit;
using IEmployeeRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.CoreHr.Employee;

public class ChangeEmployeePositionCommandHandlerTests
{
    // Feature IEmployeeRepository (not Common): GetTrackedByIdAsync lives there.
    // ApproveAccessGrantRequestCommandHandler.cs imports
    // ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IPositionRepository> _positions = new();
    private readonly Mock<IPositionAssignmentRepository> _assignments = new();
    private readonly IUnitOfWork _unitOfWork = new FakeUnitOfWork();
    private readonly Mock<ICurrentUser> _currentUser = new();
    private readonly Mock<IPermissionRepository> _permissionRepository = new();
    private readonly Mock<IAccessGrantRequestRepository> _accessGrantRequestRepository = new();
    private readonly Mock<IDateTimeProvider> _clock = new();
    private readonly Mock<IOutboxWriter> _outboxWriter = new();
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<ITenantRepository> _tenantRepository = new();
    private readonly Mock<IEmployeeOffboardingLockGuard> _offboardingLockGuard = new();
    private readonly Mock<IEmployeeManageScopeGuard> _manageScopeGuard = new();
    private readonly Mock<IPositionRoleSync> _positionRoleSync = new();

    private ChangeEmployeePositionCommandHandler CreateHandler() =>
        new(
            _employees.Object,
            _positions.Object,
            _assignments.Object,
            _unitOfWork,
            _currentUser.Object,
            _permissionRepository.Object,
            _accessGrantRequestRepository.Object,
            _clock.Object,
            _outboxWriter.Object,
            _userRepository.Object,
            _tenantRepository.Object,
            _offboardingLockGuard.Object,
            _manageScopeGuard.Object,
            _positionRoleSync.Object);

    private void SetupNonSelfCaller(Guid tenantId, Guid employeeId)
    {
        var callerUserId = Guid.NewGuid();
        var employeeUserId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(callerUserId);
        _employees
            .Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee
            {
                Id = employeeId,
                TenantId = tenantId,
                UserId = employeeUserId,
                LegalEntityId = Guid.NewGuid(),
            });
    }

    [Fact]
    public async Task Handle_EmployeeOutsideCallerScope_ReturnsForbidden_BeforeLockCheck()
    {
        var tenantId = Guid.NewGuid(); var employeeId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _manageScopeGuard.Setup(g => g.EnsureCanManage(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ONEVO.Application.Common.Models.Result.Forbidden("You do not have access to manage this employee."));

        var result = await CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, Guid.NewGuid(), DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal("You do not have access to manage this employee.", result.Error);
        _offboardingLockGuard.Verify(g => g.EnsureMutable(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

        [Fact]
        public async Task Handle_OffboardedEmployee_ReturnsConflict()
        {
            var tenantId = Guid.NewGuid();
            var employeeId = Guid.NewGuid();
            SetupNonSelfCaller(tenantId, employeeId);
            _offboardingLockGuard
                .Setup(g => g.EnsureMutable(tenantId, employeeId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(ONEVO.Application.Common.Models.Result.Conflict("This employee's record is read-only after offboarding completion."));

            var result = await CreateHandler().Handle(
                new ChangeEmployeePositionCommand(employeeId, Guid.NewGuid(), DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
                CancellationToken.None);

            Assert.False(result.IsSuccess);
            Assert.Equal(409, result.StatusCode);
        }

        [Fact]
        public async Task Handle_PositionAtCapacity_ReturnsConflict_AfterAttemptingCreate()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        var oldAssignmentId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        _employees.Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, LegalEntityId = Guid.NewGuid() });
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = newPositionId, TenantId = tenantId, IsActive = true });
        _assignments
            .Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment
            {
                Id = oldAssignmentId,
                TenantId = tenantId,
                EmployeeId = employeeId,
                EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            });
        _assignments
            .Setup(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _assignments
            .Setup(a => a.TryCreateActiveAssignmentAsync(tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid?)null);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(409, result.StatusCode);
        _assignments.Verify(
            a => a.TryCreateActiveAssignmentAsync(tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _assignments.Verify(
            a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_SeatAvailable_EndsCurrentAssignmentAndCreatesNew()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        var oldAssignmentId = Guid.NewGuid();
        var newAssignmentId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        _employees.Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, LegalEntityId = Guid.NewGuid() });
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = newPositionId, TenantId = tenantId, IsActive = true });
        _assignments
            .Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment
            {
                Id = oldAssignmentId,
                TenantId = tenantId,
                EmployeeId = employeeId,
                EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            });
        _assignments
            .Setup(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _assignments
            .Setup(a => a.TryCreateActiveAssignmentAsync(tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(newAssignmentId);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        _assignments.Verify(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
        _assignments.Verify(
            a => a.TryCreateActiveAssignmentAsync(tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Once);        _positionRoleSync.Verify(s => s.ReconcileUsersAsync(
            tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<PositionRoleSyncOptions>(), It.IsAny<CancellationToken>()), Times.Once);
        // The role rows are tracked entities: they need a save inside the transaction.
        Assert.Equal(1, ((FakeUnitOfWork)_unitOfWork).SaveCallCount);
    }

    [Fact]
    public async Task Handle_PositionNotFoundInEmployeesLegalEntity_ReturnsNotFound()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        _employees.Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, UserId = Guid.NewGuid(), LegalEntityId = Guid.NewGuid() });
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Position?)null);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(404, result.StatusCode);
    }

    [Fact]
    public async Task Handle_UniqueConstraintConflictOnCreate_ReturnsConflict()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        var oldAssignmentId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        _employees.Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, LegalEntityId = Guid.NewGuid() });
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = newPositionId, TenantId = tenantId, IsActive = true });
        _assignments
            .Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment
            {
                Id = oldAssignmentId,
                TenantId = tenantId,
                EmployeeId = employeeId,
                EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            });
        _assignments
            .Setup(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _assignments
            .Setup(a => a.TryCreateActiveAssignmentAsync(tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintConflictException(new Exception("duplicate key value violates unique constraint")));

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(409, result.StatusCode);
        Assert.Contains("refresh", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Handle_EndActiveReturnsFalse_ReturnsConflict()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        var oldAssignmentId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(Guid.NewGuid());
        _employees.Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, LegalEntityId = Guid.NewGuid() });
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = newPositionId, TenantId = tenantId, IsActive = true });
        _assignments
            .Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment
            {
                Id = oldAssignmentId,
                TenantId = tenantId,
                EmployeeId = employeeId,
                EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            });
        _assignments
            .Setup(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(409, result.StatusCode);
        _assignments.Verify(
            a => a.TryCreateActiveAssignmentAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_TargetIsCallersOwnEmployee_ReturnsForbidden()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(userId);
        _employees
            .Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, UserId = userId, LegalEntityId = Guid.NewGuid() });

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, Guid.NewGuid(), DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal("You cannot change your own position.", result.Error);
        _positions.Verify(p => p.GetByIdForLegalEntityAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SensitivePosition_NoApprovers_ReturnsUnprocessable()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() });
        _permissionRepository.Setup(p => p.ListUserIdsWithPermissionCodeAsync(tenantId, "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid>());

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(422, result.StatusCode);
    }

    [Fact]
    public async Task Handle_SensitivePosition_CreatesAccessGrantRequest_DoesNotTouchCurrentAssignment()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        var approverUserId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        var accessTemplate = new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() };
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(accessTemplate);
        _permissionRepository.Setup(p => p.ListUserIdsWithPermissionCodeAsync(tenantId, "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { approverUserId });
        _assignments
            .Setup(a => a.TryReservePositionAssignmentAsync(tenantId, employeeId, positionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        _accessGrantRequestRepository.Verify(r => r.AddAsync(
            It.Is<AccessGrantRequest>(g => g.ActionType == AccessGrantActionType.PositionChange && g.EmployeeId == employeeId),
            It.IsAny<CancellationToken>()), Times.Once);
        _assignments.Verify(a => a.EndActiveAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Never);
        // Pending approval: the employee is not in the new position yet, so their roles stay.
        _positionRoleSync.Verify(s => s.ReconcileUsersAsync(
            It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<PositionRoleSyncOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_SensitivePosition_EnqueuesApprovalEmail_BeforeSaveChanges()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        var approverUserId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid(), Name = "CFO" });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() });
        _permissionRepository.Setup(p => p.ListUserIdsWithPermissionCodeAsync(tenantId, "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { approverUserId });
        _assignments
            .Setup(a => a.TryReservePositionAssignmentAsync(tenantId, employeeId, positionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _userRepository.Setup(u => u.GetByIdAsync(approverUserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Email = "approver@test.dev" });

        var saveCountAtEnqueue = int.MaxValue;
        var repoSaveCount = 0;
        var fake = (FakeUnitOfWork)_unitOfWork;
        _accessGrantRequestRepository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                Assert.True(fake.IsInTransaction);
                repoSaveCount++;
            })
            .ReturnsAsync(1);
        _outboxWriter
            .Setup(w => w.EnqueueAsync(
                OutboxMessageTypes.PositionChangeApprovalRequestEmail,
                It.IsAny<PositionChangeApprovalRequestEmailPayload>(),
                tenantId,
                It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                Assert.True(fake.IsInTransaction);
                saveCountAtEnqueue = repoSaveCount;
            })
            .Returns(Task.CompletedTask);

        var result = await CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, saveCountAtEnqueue);
        Assert.Equal(1, repoSaveCount);
        Assert.Equal(1, fake.TransactionCallCount);
        _outboxWriter.Verify(w => w.EnqueueAsync(
            OutboxMessageTypes.PositionChangeApprovalRequestEmail,
            It.IsAny<PositionChangeApprovalRequestEmailPayload>(),
            tenantId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_SensitivePosition_NullDepartmentId_ReturnsUnprocessable_WithoutReserving()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = null });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() });

        var result = await CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(422, result.StatusCode);
        _assignments.Verify(
            a => a.TryReservePositionAssignmentAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_SensitivePosition_SaveFailure_ReserveAndSaveShareATransaction()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        var approverUserId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() });
        _permissionRepository.Setup(p => p.ListUserIdsWithPermissionCodeAsync(tenantId, "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Guid> { approverUserId });

        var fake = (FakeUnitOfWork)_unitOfWork;
        var reserveInsideTransaction = false;
        var saveInsideTransaction = false;
        _assignments
            .Setup(a => a.TryReservePositionAssignmentAsync(tenantId, employeeId, positionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .Callback(() => reserveInsideTransaction = fake.IsInTransaction)
            .ReturnsAsync(Guid.NewGuid());
        _accessGrantRequestRepository
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => saveInsideTransaction = fake.IsInTransaction)
            .ThrowsAsync(new InvalidOperationException("simulated database save failure"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None));

        Assert.True(reserveInsideTransaction);
        Assert.True(saveInsideTransaction);
        Assert.Equal(1, fake.TransactionCallCount);
    }

    [Fact]
    public async Task Handle_SensitivePosition_DuplicatePending_ReturnsConflict_WithoutReserving()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() });
        _accessGrantRequestRepository
            .Setup(r => r.AnyPendingByEmployeeAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var result = await CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(409, result.StatusCode);
        _assignments.Verify(
            a => a.TryReservePositionAssignmentAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_SensitivePosition_ActorHasRolesManage_BypassesApprovalAndActivatesImmediately()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        var oldAssignmentId = Guid.NewGuid();
        var reservedAssignmentId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        var accessTemplate = new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() };
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(accessTemplate);
        _permissionRepository
            .Setup(p => p.UserHasPermissionCodeAsync(It.IsAny<Guid>(), "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _assignments
            .Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment
            {
                Id = oldAssignmentId,
                TenantId = tenantId,
                EmployeeId = employeeId,
                EffectiveFrom = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)),
            });
        _assignments
            .Setup(a => a.TryReservePositionAssignmentAsync(tenantId, employeeId, positionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(reservedAssignmentId);
        _assignments
            .Setup(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _assignments
            .Setup(a => a.ActivatePlannedAsync(tenantId, reservedAssignmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        AccessGrantRequest? addedRequest = null;
        _accessGrantRequestRepository.Setup(r => r.AddAsync(It.IsAny<AccessGrantRequest>(), It.IsAny<CancellationToken>()))
            .Callback<AccessGrantRequest, CancellationToken>((r, _) => addedRequest = r)
            .Returns(Task.CompletedTask);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Transfer"),
            CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.PendingApproval);
        _assignments.Verify(a => a.EndActiveAsync(tenantId, oldAssignmentId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()), Times.Once);
        _assignments.Verify(a => a.ActivatePlannedAsync(tenantId, reservedAssignmentId, It.IsAny<CancellationToken>()), Times.Once);
        Assert.NotNull(addedRequest);
        Assert.Equal("Approved", addedRequest!.ApprovalStatus);
        Assert.NotNull(addedRequest.DecidedByUserId);
        Assert.NotNull(addedRequest.DecidedAt);
        Assert.Equal("Self-authorized: requester holds roles:manage.", addedRequest.DecisionNote);
        _positionRoleSync.Verify(s => s.ReconcileUsersAsync(
            tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<PositionRoleSyncOptions>(), It.IsAny<CancellationToken>()), Times.Once);
        _outboxWriter.Verify(w => w.EnqueueAsync(
            OutboxMessageTypes.PositionChangeApprovalRequestEmail,
            It.IsAny<PositionChangeApprovalRequestEmailPayload>(),
            It.IsAny<Guid?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_TargetIsCallersOwnEmployee_EvenWithRolesManage_ReturnsForbidden()
    {
        var tenantId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        _currentUser.Setup(c => c.TenantId).Returns(tenantId);
        _currentUser.Setup(c => c.UserId).Returns(userId);
        _employees
            .Setup(e => e.GetTrackedByIdAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.Employee { Id = employeeId, TenantId = tenantId, UserId = userId, LegalEntityId = Guid.NewGuid() });
        _permissionRepository
            .Setup(p => p.UserHasPermissionCodeAsync(userId, "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, Guid.NewGuid(), DateOnly.FromDateTime(DateTime.UtcNow), "Promotion"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(403, result.StatusCode);
        Assert.Equal("You cannot change your own position.", result.Error);
    }

    [Fact]
    public async Task Handle_SensitivePosition_BypassApproval_ActivationFails_ReturnsConflict()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        var reservedAssignmentId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = positionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, positionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { Id = Guid.NewGuid(), RequiresApproval = true, RoleId = Guid.NewGuid() });
        _permissionRepository
            .Setup(p => p.UserHasPermissionCodeAsync(It.IsAny<Guid>(), "roles:manage", It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _assignments
            .Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment?)null);
        _assignments
            .Setup(a => a.TryReservePositionAssignmentAsync(tenantId, employeeId, positionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(reservedAssignmentId);
        _assignments
            .Setup(a => a.ActivatePlannedAsync(tenantId, reservedAssignmentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var handler = CreateHandler();
        var result = await handler.Handle(
            new ChangeEmployeePositionCommand(employeeId, positionId, DateOnly.FromDateTime(DateTime.UtcNow), "Transfer"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(409, result.StatusCode);
        _accessGrantRequestRepository.Verify(r => r.AddAsync(It.IsAny<AccessGrantRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_Requires_ReportsToEmployeeId_When_New_Position_Target_Is_Pooled()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        var pooledTargetId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = newPositionId, TenantId = tenantId, IsActive = true, ReportsToPositionId = pooledTargetId, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { RequiresApproval = false, RoleId = Guid.NewGuid() });
        _assignments.Setup(a => a.GetActiveHoldersAsync(tenantId, pooledTargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PositionActiveHolder>
            {
                new(Guid.NewGuid(), "A", "One", "a@acme.test", null),
                new(Guid.NewGuid(), "B", "Two", "b@acme.test", null),
            });

        var result = await CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Transfer"),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(422, result.StatusCode);
    }

    [Fact]
    public async Task Handle_Passes_ReportsToEmployeeId_Into_TryCreateActiveAssignmentAsync_For_Immediate_Changes()
    {
        var tenantId = Guid.NewGuid();
        var employeeId = Guid.NewGuid();
        var newPositionId = Guid.NewGuid();
        var chosenManagerId = Guid.NewGuid();
        SetupNonSelfCaller(tenantId, employeeId);
        _positions.Setup(p => p.GetByIdForLegalEntityAsync(tenantId, It.IsAny<Guid>(), newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Position { Id = newPositionId, TenantId = tenantId, IsActive = true, DepartmentId = Guid.NewGuid() });
        _positions.Setup(p => p.GetAccessTemplateByPositionAsync(tenantId, newPositionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PositionAccessTemplate { RequiresApproval = false, RoleId = Guid.NewGuid() });
        _assignments.Setup(a => a.GetActivePrimaryAsync(tenantId, employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment?)null);
        _assignments.Setup(a => a.TryCreateActiveAssignmentAsync(
                tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), chosenManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        await CreateHandler().Handle(
            new ChangeEmployeePositionCommand(employeeId, newPositionId, DateOnly.FromDateTime(DateTime.UtcNow), "Transfer", chosenManagerId),
            CancellationToken.None);

        _assignments.Verify(a => a.TryCreateActiveAssignmentAsync(
            tenantId, employeeId, newPositionId, It.IsAny<DateOnly>(), It.IsAny<Guid>(), chosenManagerId, It.IsAny<CancellationToken>()),
            Times.Once);
    }
}
