using FluentAssertions;
using Moq;
using ONEVO.Application.Features.DevPlatform.ConfigurationTemplates.Execution.TimeOff;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Type.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Type.Services;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Type.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Tests.Unit.Features.Leave.Policy;
using Xunit;

namespace ONEVO.Tests.Unit.Features.DevPlatform.ConfigurationTemplates;

public sealed class TimeOffPolicyTemplateExecutorTests
{
    private const string FixturePayload = """
        {
          "schema_version": 1,
          "leave_types": [
            {
              "code": "TAL", "name": "Test Annual", "description": null, "color": "#2563EB", "icon": null,
              "is_paid": true, "applicable_gender": "all", "requires_document": false,
              "document_required_after_hours": null, "accepted_document_types": [],
              "policies": [
                { "name": "Test Annual - standard", "description": null, "amount_hours": 112, "amount_period": "year",
                  "carry_forward_cap_hours": 40, "carry_forward_expiry_months": 3, "eligible_from": "after_probation",
                  "eligible_after_months": null, "minimum_notice_days": 3, "min_request_hours": 4,
                  "max_request_hours": null, "max_team_absence_percent": null, "approval_mode": "any_one" }
              ]
            },
            {
              "code": "TSL", "name": "Test Sick", "description": null, "color": "#DC2626", "icon": null,
              "is_paid": true, "applicable_gender": "all", "requires_document": true,
              "document_required_after_hours": 16, "accepted_document_types": ["pdf"],
              "policies": [
                { "name": "Test Sick - standard", "description": null, "amount_hours": 56, "amount_period": "year",
                  "carry_forward_cap_hours": null, "carry_forward_expiry_months": null, "eligible_from": "immediately",
                  "eligible_after_months": null, "minimum_notice_days": 0, "min_request_hours": 4,
                  "max_request_hours": null, "max_team_absence_percent": null, "approval_mode": "any_one" }
              ]
            }
          ]
        }
        """;

    private readonly PolicyTestHarness _h = new();
    private readonly Mock<ILeaveTypeRepository> _leaveTypes = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();
    private readonly List<LeaveType> _createdTypes = [];

    public TimeOffPolicyTemplateExecutorTests()
    {
        // The leave type repository and the policy repository share one store, as they do in the database.
        _leaveTypes.Setup(r => r.ExistsByCodeAsync(It.IsAny<Guid>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid tenantId, string code, Guid? _, CancellationToken _) =>
                _h.Repository.LeaveTypes.Any(t => t.TenantId == tenantId && t.Code == code));
        _leaveTypes.Setup(r => r.ExistsByNameAsync(It.IsAny<Guid>(), It.IsAny<string>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid tenantId, string name, Guid? _, CancellationToken _) =>
                _h.Repository.LeaveTypes.Any(t => t.TenantId == tenantId && t.Name == name));
        _leaveTypes.Setup(r => r.AddAsync(It.IsAny<LeaveType>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveType, CancellationToken>((t, _) =>
            {
                _createdTypes.Add(t);
                _h.Repository.LeaveTypes.Add(t);
            });
        _legalEntities.Setup(r => r.ListAccessibleAsync(_h.TenantId, It.IsAny<Guid>(), true, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LegalEntity { Id = _h.CompanyId, TenantId = _h.TenantId, Name = "Dapi Technologies" }]);
    }

    private TimeOffPolicyTemplateExecutor BuildSut()
    {
        var assignments = new LeavePolicyAssignmentService(_h.Repository, _h.UnitOfWork, _h.Clock.Object);
        return new TimeOffPolicyTemplateExecutor(
            new LeaveTypeCreationService(_leaveTypes.Object, _h.Clock.Object),
            new LeavePolicyCreationService(_h.Repository, _h.Clock.Object, assignments, _h.Approvers.Object),
            _leaveTypes.Object,
            _legalEntities.Object);
    }

    [Fact]
    public async Task ValidatePayload_Fixture_IsValid()
    {
        (await BuildSut().ValidatePayloadAsync(FixturePayload)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"schema_version": 2, "leave_types": []}""", "schema_version")]
    [InlineData("""{"schema_version": 1, "leave_types": []}""", "at least one time off type")]
    [InlineData("""{"schema_version": 1, "leave_types": [], "extra": true}""", "not a valid time_off_policy payload")]
    [InlineData("""{"schema_version": 1, "leave_types": "nope"}""", "not a valid time_off_policy payload")]
    public async Task ValidatePayload_BadShape_IsRejected(string payload, string expected)
    {
        (await BuildSut().ValidatePayloadAsync(payload)).Should().Contain(e => e.Contains(expected));
    }

    [Fact]
    public async Task ValidatePayload_UsesTheLeaveValidators()
    {
        var bad = FixturePayload
            .Replace("\"#2563EB\"", "\"blue\"")                   // leave type colour rule
            .Replace("\"amount_hours\": 112", "\"amount_hours\": 0"); // policy hours rule

        var errors = (await BuildSut().ValidatePayloadAsync(bad));

        errors.Should().Contain(e => e.Contains("TAL") && e.Contains("#RRGGBB"));
        errors.Should().Contain(e => e.Contains("TAL") && e.Contains("Amount Hours"));
    }

    [Fact]
    public async Task ValidatePayload_DuplicateCodesAndPolicyNames_AreRejected()
    {
        var duplicate = FixturePayload.Replace("\"TSL\"", "\"tal\"").Replace("Test Sick - standard", "Test Annual - standard");

        var errors = (await BuildSut().ValidatePayloadAsync(duplicate));

        errors.Should().Contain(e => e.Contains("code is listed twice"));
        errors.Should().Contain(e => e.Contains("policy name is listed twice"));
    }

    [Fact]
    public async Task ExecuteAsync_CreatesTypesAndPolicies_AssignedToEveryCompany()
    {
        var result = await BuildSut().ExecuteAsync(_h.TenantId, FixturePayload, CancellationToken.None);

        result.Warnings.Should().BeEmpty();
        result.Created.Should().HaveCount(4);
        _createdTypes.Select(t => t.Code).Should().BeEquivalentTo(["TAL", "TSL"]);
        _createdTypes.Should().OnlyContain(t => t.TenantId == _h.TenantId);
        var sick = _createdTypes.Single(t => t.Code == "TSL");
        sick.RequiresDocument.Should().BeTrue();
        sick.DocumentRequiredAfterHours.Should().Be(16);

        var policies = _h.Repository.Policies.Where(p => p.TenantId == _h.TenantId && _createdTypes.Select(t => t.Id).Contains(p.LeaveTypeId)).ToList();
        policies.Select(p => p.Name).Should().BeEquivalentTo(["Test Annual - standard", "Test Sick - standard"]);
        var annualVersion = _h.Repository.Versions.Single(v => v.LeavePolicyId == policies.Single(p => p.Name == "Test Annual - standard").Id);
        annualVersion.AmountHours.Should().Be(112);
        annualVersion.EligibleFrom.Should().Be(LeaveEligibility.AfterProbation);
        _h.Repository.Assignments
            .Where(a => policies.Select(p => p.Id).Contains(a.LeavePolicyId))
            .Should().HaveCount(2).And.OnlyContain(a =>
                a.TargetKind == LeavePolicyTargetKinds.LegalEntity && a.TargetId == _h.CompanyId && a.TenantId == _h.TenantId);
    }

    [Fact]
    public async Task ExecuteAsync_SecondApply_SkipsEverything_AndReportsIt()
    {
        var sut = BuildSut();
        await sut.ExecuteAsync(_h.TenantId, FixturePayload, CancellationToken.None);
        var policiesAfterFirst = _h.Repository.Policies.Count;

        var second = await sut.ExecuteAsync(_h.TenantId, FixturePayload, CancellationToken.None);

        second.Created.Should().BeEmpty();
        second.Warnings.Should().HaveCount(2).And.OnlyContain(w => w.Contains("already exists"));
        _createdTypes.Should().HaveCount(2);
        _h.Repository.Policies.Should().HaveCount(policiesAfterFirst);
    }

    [Fact]
    public async Task ExecuteAsync_PolicyNameTaken_SkipsOnlyThatPolicy()
    {
        var sut = BuildSut();
        // Another leave type of the tenant already uses one of the template's policy names.
        await sut.ExecuteAsync(_h.TenantId, FixturePayload.Replace("\"TSL\"", "\"OTH\"").Replace("Test Sick\"", "Other\"")
            .Replace("\"TAL\"", "\"OLD\"").Replace("\"Test Annual\"", "\"Old Annual\"").Replace("Test Annual - standard", "unrelated"),
            CancellationToken.None);

        var result = await sut.ExecuteAsync(_h.TenantId, FixturePayload, CancellationToken.None);

        result.Created.Should().Contain("Time off type TAL (Test Annual)");
        result.Created.Should().Contain("Time off policy \"Test Annual - standard\" for TAL");
        result.Warnings.Should().ContainSingle(w => w.Contains("Test Sick - standard") && w.Contains("skipped"));
    }

    [Fact]
    public async Task ExecuteAsync_OtherTenantsLeaveTypes_DoNotCauseSkips()
    {
        _h.Repository.LeaveTypes.Add(new LeaveType { Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), Code = "TAL", Name = "Test Annual", IsActive = true });

        var result = await BuildSut().ExecuteAsync(_h.TenantId, FixturePayload, CancellationToken.None);

        result.Warnings.Should().BeEmpty();
        _createdTypes.Should().HaveCount(2);
    }
}
