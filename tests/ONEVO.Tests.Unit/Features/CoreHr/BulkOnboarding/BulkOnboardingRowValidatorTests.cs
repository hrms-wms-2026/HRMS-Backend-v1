using Moq;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Onboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.OnboardingDrafts.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.Models;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.CoreHr.BulkOnboarding;

public sealed class BulkOnboardingRowValidatorTests
{
    private readonly Mock<IDepartmentRepository> _departmentRepositoryMock = new();
    private readonly Mock<IPositionRepository> _positionRepositoryMock = new();
    private readonly Mock<IWorkModeRepository> _workModeRepositoryMock = new();
    private readonly Mock<IEmploymentTypeRepository> _employmentTypeRepositoryMock = new();
    private readonly Mock<IEmployeeRepository> _employeeRepositoryMock = new();
    private readonly Mock<IPositionAssignmentRepository> _positionAssignments = new();
    private readonly Mock<IChecklistTemplateRepository> _checklistTemplateRepositoryMock = new();
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly BulkOnboardingBatch _batch;
    private readonly BulkOnboardingRowValidator _validator;

    public BulkOnboardingRowValidatorTests()
    {
        _batch = new BulkOnboardingBatch
        {
            LegalEntityId = Guid.NewGuid(),
            DefaultEmploymentType = "full_time",
            DefaultWorkModeId = Guid.NewGuid(),
        };
        _employeeRepositoryMock
            .Setup(r => r.EmployeeExistsInLegalEntityAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _employeeRepositoryMock
            .Setup(r => r.EmployeeNumberExistsAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _employmentTypeRepositoryMock
            .Setup(r => r.GetIdByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _departmentRepositoryMock
            .Setup(r => r.ListByLegalEntityAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Department>());
        _positionRepositoryMock
            .Setup(r => r.ListByLegalEntityAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Position>());
        _workModeRepositoryMock
            .Setup(r => r.ListByLegalEntityAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _checklistTemplateRepositoryMock
            .Setup(r => r.ListOnboardingMatchesAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        _validator = new BulkOnboardingRowValidator(
            _departmentRepositoryMock.Object,
            _positionRepositoryMock.Object,
            _positionAssignments.Object,
            _workModeRepositoryMock.Object,
            _employmentTypeRepositoryMock.Object,
            _employeeRepositoryMock.Object,
            _checklistTemplateRepositoryMock.Object);
    }

    [Fact]
    public async Task ValidateRowAsync_MissingWorkEmail_ReturnsInvalidWithReason()
    {
        var raw = new Dictionary<string, string> { ["First Name"] = "Jane", ["Last Name"] = "Doe" };
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name",
            ["lastName"] = "Last Name",
            ["workEmail"] = null,
        };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, raw, mapping, new HashSet<string>(), CancellationToken.None);

        Assert.False(outcome.IsValid);
        Assert.Contains("email", outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ValidateRowAsync_DepartmentNameNotFound_ReturnsInvalidPointingAtOrgSettings()
    {
        _departmentRepositoryMock.Setup(r => r.ListByLegalEntityAsync(_tenantId, _batch.LegalEntityId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Department>());
        var raw = new Dictionary<string, string>
        {
            ["First Name"] = "Jane",
            ["Last Name"] = "Doe",
            ["Email"] = "jane@acme.com",
            ["Start"] = "2026-09-01",
            ["Dept"] = "Ghost Dept",
        };
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name",
            ["lastName"] = "Last Name",
            ["workEmail"] = "Email",
            ["startDate"] = "Start",
            ["department"] = "Dept",
        };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, raw, mapping, new HashSet<string>(), CancellationToken.None);

        Assert.False(outcome.IsValid);
        Assert.Contains("Ghost Dept", outcome.ErrorMessage);
        Assert.Contains("Organization", outcome.ErrorMessage);
    }

    [Fact]
    public async Task ValidateRowAsync_DuplicateEmailWithinFile_ReturnsInvalid()
    {
        var raw = new Dictionary<string, string>
        {
            ["First Name"] = "Jane",
            ["Last Name"] = "Doe",
            ["Email"] = "jane@acme.com",
            ["Start"] = "2026-09-01",
        };
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name",
            ["lastName"] = "Last Name",
            ["workEmail"] = "Email",
            ["startDate"] = "Start",
        };
        var seen = new HashSet<string> { "jane@acme.com" };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, raw, mapping, seen, CancellationToken.None);

        Assert.False(outcome.IsValid);
        Assert.Contains("duplicate", outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ValidateRowAsync_AllFieldsResolve_ReturnsValidWithResolvedIds()
    {
        var department = new Department { Id = Guid.NewGuid(), Name = "Engineering", TenantId = _tenantId };
        _departmentRepositoryMock.Setup(r => r.ListByLegalEntityAsync(_tenantId, _batch.LegalEntityId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Department> { department });
        _employeeRepositoryMock.Setup(r => r.EmployeeExistsInLegalEntityAsync(_tenantId, _batch.LegalEntityId, "jane@acme.com", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _employmentTypeRepositoryMock.Setup(r => r.GetIdByCodeAsync("full_time", It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var raw = new Dictionary<string, string>
        {
            ["First Name"] = "Jane",
            ["Last Name"] = "Doe",
            ["Email"] = "jane@acme.com",
            ["Start"] = "2026-09-01",
            ["Type"] = "full_time",
            ["Dept"] = "Engineering",
        };
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name",
            ["lastName"] = "Last Name",
            ["workEmail"] = "Email",
            ["startDate"] = "Start",
            ["employmentType"] = "Type",
            ["department"] = "Dept",
        };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, raw, mapping, new HashSet<string>(), CancellationToken.None);

        Assert.True(outcome.IsValid);
        Assert.Equal(department.Id, outcome.DepartmentId);
    }

    [Fact]
    public async Task ValidateRowAsync_Requires_ReportingManager_Column_When_Position_Target_Is_Pooled()
    {
        var positionId = Guid.NewGuid();
        var pooledTargetId = Guid.NewGuid();
        _positionRepositoryMock.Setup(p => p.ListByLegalEntityAsync(_tenantId, It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Position> { new() { Id = positionId, Name = "Junior Engineer", ReportsToPositionId = pooledTargetId } });
        _positionAssignments.Setup(a => a.GetActiveHoldersAsync(_tenantId, pooledTargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PositionActiveHolder>
            {
                new(Guid.NewGuid(), "A", "One", "a@acme.test", null),
                new(Guid.NewGuid(), "B", "Two", "b@acme.test", null),
            });

        var rawData = new Dictionary<string, string>
        {
            ["First Name"] = "Jane", ["Last Name"] = "Doe", ["Email"] = "jane@acme.com",
            ["Start"] = "2026-09-01", ["Position"] = "Junior Engineer",
        };
        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name", ["lastName"] = "Last Name", ["workEmail"] = "Email",
            ["startDate"] = "Start", ["position"] = "Position",
        };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, rawData, mapping, new HashSet<string>(), CancellationToken.None);

        Assert.False(outcome.IsValid);
        Assert.Contains("Reporting Manager", outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ValidateRowAsync_Resolves_ReportingManager_By_Email()
    {
        var positionId = Guid.NewGuid();
        var pooledTargetId = Guid.NewGuid();
        var chosenManagerId = Guid.NewGuid();
        _positionRepositoryMock.Setup(p => p.ListByLegalEntityAsync(_tenantId, It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Position> { new() { Id = positionId, Name = "Junior Engineer", ReportsToPositionId = pooledTargetId } });
        _positionAssignments.Setup(a => a.GetActiveHoldersAsync(_tenantId, pooledTargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PositionActiveHolder>
            {
                new(chosenManagerId, "A", "One", "a@acme.test", null),
                new(Guid.NewGuid(), "B", "Two", "b@acme.test", null),
            });
        _employeeRepositoryMock.Setup(r => r.FindIdByEmailInLegalEntityAsync(
                _tenantId, _batch.LegalEntityId, "a@acme.test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(chosenManagerId);
        _positionAssignments.Setup(a => a.GetActivePrimaryAsync(_tenantId, chosenManagerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment { EmployeeId = chosenManagerId });

        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name", ["lastName"] = "Last Name", ["workEmail"] = "Email",
            ["startDate"] = "Start", ["position"] = "Position", ["reportingManager"] = "Reports To",
        };
        var rawData = new Dictionary<string, string>
        {
            ["First Name"] = "Jane", ["Last Name"] = "Doe", ["Email"] = "jane@acme.com",
            ["Start"] = "2026-09-01", ["Position"] = "Junior Engineer", ["Reports To"] = "a@acme.test",
        };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, rawData, mapping, new HashSet<string>(), CancellationToken.None);

        Assert.True(outcome.IsValid);
        Assert.Equal(chosenManagerId, outcome.ReportsToEmployeeId);
    }

    [Fact]
    public async Task ValidateRowAsync_Fails_When_ReportingManager_Email_Not_A_Current_Holder()
    {
        var positionId = Guid.NewGuid();
        var pooledTargetId = Guid.NewGuid();
        _positionRepositoryMock.Setup(p => p.ListByLegalEntityAsync(_tenantId, It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Position> { new() { Id = positionId, Name = "Junior Engineer", ReportsToPositionId = pooledTargetId } });
        _positionAssignments.Setup(a => a.GetActiveHoldersAsync(_tenantId, pooledTargetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PositionActiveHolder>
            {
                new(Guid.NewGuid(), "A", "One", "a@acme.test", null),
                new(Guid.NewGuid(), "B", "Two", "b@acme.test", null),
            });

        var mapping = new Dictionary<string, string?>
        {
            ["firstName"] = "First Name", ["lastName"] = "Last Name", ["workEmail"] = "Email",
            ["startDate"] = "Start", ["position"] = "Position", ["reportingManager"] = "Reports To",
        };
        var rawData = new Dictionary<string, string>
        {
            ["First Name"] = "Jane", ["Last Name"] = "Doe", ["Email"] = "jane@acme.com",
            ["Start"] = "2026-09-01", ["Position"] = "Junior Engineer", ["Reports To"] = "not-a-holder@acme.test",
        };

        var outcome = await _validator.ValidateRowAsync(_tenantId, _batch, rawData, mapping, new HashSet<string>(), CancellationToken.None);

        Assert.False(outcome.IsValid);
    }

    private static readonly Dictionary<string, string?> ManagerMapping = new()
    {
        ["firstName"] = "First Name", ["lastName"] = "Last Name", ["workEmail"] = "Email",
        ["startDate"] = "Start", ["reportingManager"] = "Reports To",
    };

    private static Dictionary<string, string> ManagerRow(string managerEmail) => new()
    {
        ["First Name"] = "Jane", ["Last Name"] = "Doe", ["Email"] = "jane@acme.com",
        ["Start"] = "2026-09-01", ["Reports To"] = managerEmail,
    };

    [Fact]
    public async Task ValidateRowAsync_ReportingManagerIsAnActiveEmployee_IsUsedEvenWithoutSeveralHolders()
    {
        var managerId = Guid.NewGuid();
        _employeeRepositoryMock.Setup(r => r.FindIdByEmailInLegalEntityAsync(
                _tenantId, _batch.LegalEntityId, "Boss@Acme.test", It.IsAny<CancellationToken>()))
            .ReturnsAsync(managerId);
        _positionAssignments.Setup(a => a.GetActivePrimaryAsync(_tenantId, managerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ONEVO.Domain.Features.CoreHr.Entities.PositionAssignment { EmployeeId = managerId });

        var outcome = await _validator.ValidateRowAsync(
            _tenantId, _batch, ManagerRow(" Boss@Acme.test "), ManagerMapping, new HashSet<string>(), CancellationToken.None);

        Assert.True(outcome.IsValid);
        Assert.Equal(managerId, outcome.ReportsToEmployeeId);
    }

    [Fact]
    public async Task ValidateRowAsync_ReportingManagerIsAnotherRowOfTheFile_IsValidAndLinkedLater()
    {
        var outcome = await _validator.ValidateRowAsync(
            _tenantId, _batch, ManagerRow("Lead@Acme.test"), ManagerMapping, new HashSet<string>(), CancellationToken.None,
            workEmailsInFile: new HashSet<string> { "jane@acme.com", "lead@acme.test" });

        Assert.True(outcome.IsValid);
        Assert.Null(outcome.ReportsToEmployeeId);
    }

    [Fact]
    public async Task ValidateRowAsync_ReportingManagerUnknown_IsInvalid()
    {
        var outcome = await _validator.ValidateRowAsync(
            _tenantId, _batch, ManagerRow("nobody@acme.test"), ManagerMapping, new HashSet<string>(), CancellationToken.None,
            workEmailsInFile: new HashSet<string> { "jane@acme.com" });

        Assert.False(outcome.IsValid);
        Assert.Equal("reporting_manager_not_found", outcome.Error!.Code);
        Assert.Contains("nobody@acme.test", outcome.ErrorMessage);
    }

    [Fact]
    public async Task ValidateRowAsync_ReportingManagerIsThemselves_IsInvalid()
    {
        var outcome = await _validator.ValidateRowAsync(
            _tenantId, _batch, ManagerRow("JANE@acme.com"), ManagerMapping, new HashSet<string>(), CancellationToken.None,
            workEmailsInFile: new HashSet<string> { "jane@acme.com" });

        Assert.False(outcome.IsValid);
        Assert.Contains("own reporting manager", outcome.ErrorMessage);
    }
}
