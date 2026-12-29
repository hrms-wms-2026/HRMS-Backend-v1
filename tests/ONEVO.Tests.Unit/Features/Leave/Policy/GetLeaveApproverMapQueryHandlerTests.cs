using FluentAssertions;
using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Policy.DTOs.Responses;
using ONEVO.Application.Features.Leave.Policy.Queries.GetLeaveApproverMap;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Application.Features.Leave.Type.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Features.Leave.Type.Entities;
using Xunit;
using IEmployeeProfileRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Tests.Unit.Features.Leave.Policy;

public class GetLeaveApproverMapQueryHandlerTests
{
    private static readonly DateOnly Today = new(2026, 12, 29);
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly LeaveType _type = new() { Id = Guid.NewGuid(), Name = "Annual Leave" };
    private readonly List<Employee> _staff = [];
    private readonly List<Employee> _gone = [];
    private readonly Dictionary<Guid, IReadOnlyList<ResolvedLeavePolicy>> _policies = [];
    private readonly Dictionary<Guid, LeaveApproverResolution> _resolutions = [];
    private readonly HashSet<Guid> _canApprove = [];
    private IReadOnlyCollection<LeaveApproverQuestion> _asked = [];

    private Employee Person(string name, string gender = "female", DateOnly? left = null)
    {
        var person = new Employee { Id = Guid.NewGuid(), TenantId = _tenantId, FirstName = name, LastName = "Silva", Gender = gender, TerminationDate = left };
        _staff.Add(person);
        return person;
    }

    private void Policy(Employee person, string mode, params Guid?[] steps) =>
        _policies[person.Id] =
        [
            new(_type.Id, Guid.NewGuid(), "Annual - standard", new LeavePolicyVersion { ApprovalMode = mode }, [], "legal_entity", Guid.NewGuid(), "Dapi")
            {
                Approvers = steps.Select((id, i) => new LeavePolicyVersionApprover
                {
                    SequenceOrder = i + 1, EmployeeId = id, Kind = id is null ? LeavePolicyApproverKinds.Usual : LeavePolicyApproverKinds.Person,
                }).ToList(),
            },
        ];

    private async Task<LeaveApproverMapResponse> MapAsync()
    {
        var types = new Mock<ILeaveTypeRepository>();
        types.Setup(x => x.GetByIdAsync(_tenantId, _type.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_type);
        var policies = new Mock<ILeavePolicyResolver>();
        policies.Setup(x => x.ResolveForEmployeesAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), Today, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_policies);
        var approvers = new Mock<ILeaveApproverResolver>();
        approvers.Setup(x => x.ResolveManyAsync(_tenantId, It.IsAny<IReadOnlyCollection<LeaveApproverQuestion>>(), Today, Today, It.IsAny<CancellationToken>()))
            .Callback((Guid _, IReadOnlyCollection<LeaveApproverQuestion> q, DateOnly _, DateOnly _, CancellationToken _) => _asked = q)
            .ReturnsAsync(_resolutions);
        var directory = new Mock<ILeaveApproverDirectory>();
        directory.Setup(x => x.ListEligibleAsync(_tenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_staff.Where(e => _canApprove.Contains(e.Id)).ToDictionary(e => e.Id));
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(x => x.ListActiveByLegalEntityAsync(_tenantId, null, It.IsAny<CancellationToken>())).ReturnsAsync(_staff);
        employees.Setup(x => x.ListByIdsAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, CancellationToken _) =>
                _staff.Concat(_gone).Where(e => ids.Contains(e.Id)).ToDictionary(e => e.Id));
        var profiles = new Mock<IEmployeeProfileRepository>();
        profiles.Setup(x => x.ListPositionNamesAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, string>());
        var assets = new Mock<IEntityAssetRepository>();
        assets.Setup(x => x.GetPrimaryFileIdsByOwnerAsync(
                _tenantId, It.IsAny<string>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid>());
        var user = new Mock<ICurrentUser>();
        user.SetupGet(x => x.TenantId).Returns(_tenantId);
        var clock = new Mock<IDateTimeProvider>();
        clock.SetupGet(x => x.Today).Returns(Today);

        var result = await new GetLeaveApproverMapQueryHandler(
            types.Object, policies.Object, approvers.Object, directory.Object, employees.Object, profiles.Object, assets.Object, user.Object, clock.Object)
            .Handle(new GetLeaveApproverMapQuery(_type.Id), CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value!;
    }

    [Fact]
    public async Task Each_person_gets_the_outcome_a_request_of_theirs_would_have()
    {
        _type.ApplicableGender = LeaveGenderRestrictions.Female;
        var maya = Person("Maya");
        var asks = Person("Asha");
        var automatic = Person("Bina");
        var noPolicy = Person("Chitra");
        var stuck = Person("Dilani");
        var notOffered = Person("Eshan", gender: "male");
        Person("Farah", left: Today.AddDays(-3));
        _canApprove.Add(maya.Id);
        Policy(asks, LeaveApprovalModes.InOrder, (Guid?)null);
        Policy(automatic, LeaveApprovalModes.None);
        Policy(stuck, LeaveApprovalModes.AnyOne);
        Policy(notOffered, LeaveApprovalModes.AnyOne);
        _resolutions[asks.Id] = new([new(maya.Id, 1, null, LeaveApproverReasons.Manager)]);
        _resolutions[stuck.Id] = new([]);

        var map = await MapAsync();

        map.Routes.ToDictionary(r => r.EmployeeId, r => r.Outcome).Should().Equal(new Dictionary<Guid, string>
        {
            [maya.Id] = LeaveApproverMapOutcomes.NoPolicy,
            [asks.Id] = LeaveApproverMapOutcomes.Approvers,
            [automatic.Id] = LeaveApproverMapOutcomes.Automatic,
            [noPolicy.Id] = LeaveApproverMapOutcomes.NoPolicy,
            [stuck.Id] = LeaveApproverMapOutcomes.Nobody,
            [notOffered.Id] = LeaveApproverMapOutcomes.NotOffered,
        });
        map.Routes.Single(r => r.EmployeeId == asks.Id).Should().BeEquivalentTo(new
        {
            PolicyName = "Annual - standard", ApprovalMode = LeaveApprovalModes.InOrder,
            Approvers = new[] { new LeaveApproverMapStep(maya.Id, LeaveApproverReasons.Manager, null) },
        });
        _asked.Select(q => q.Employee.Id).Should().BeEquivalentTo([asks.Id, stuck.Id]);
        map.People.Where(p => p.CanApprove).Select(p => p.Name).Should().Equal("Maya Silva");
        map.People.Should().HaveCount(6);
    }

    [Fact]
    public async Task Someone_a_policy_still_names_after_they_left_is_reported_with_their_name()
    {
        var gone = new Employee { Id = Guid.NewGuid(), FirstName = "Ravi", LastName = "Perera" };
        _gone.Add(gone);
        var hr = Person("Maya");
        var asks = Person("Asha");
        Policy(asks, LeaveApprovalModes.AnyOne, gone.Id, asks.Id); // their own name on the policy is not a problem
        _resolutions[asks.Id] = new([new(hr.Id, 1, null, LeaveApproverReasons.HrForNamed)]);

        var map = await MapAsync();

        map.Routes.Single(r => r.EmployeeId == asks.Id).CanNoLongerApprove.Should().Equal(gone.Id);
        map.People.Should().Contain(p => p.EmployeeId == gone.Id && p.Name == "Ravi Perera" && !p.CanApprove);
    }

    [Fact]
    public async Task An_unknown_type_is_not_found()
    {
        var types = new Mock<ILeaveTypeRepository>();
        var result = await new GetLeaveApproverMapQueryHandler(
            types.Object, Mock.Of<ILeavePolicyResolver>(), Mock.Of<ILeaveApproverResolver>(), Mock.Of<ILeaveApproverDirectory>(),
            Mock.Of<IEmployeeRepository>(), Mock.Of<IEmployeeProfileRepository>(), Mock.Of<IEntityAssetRepository>(),
            Mock.Of<ICurrentUser>(), Mock.Of<IDateTimeProvider>()).Handle(new GetLeaveApproverMapQuery(Guid.NewGuid()), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
    }
}
