using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Request.Options;
using ONEVO.Application.Features.Leave.Request.RepositoryInterfaces;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Leave.Request;

public class LeaveApproverResolverTests
{
    private static readonly DateOnly Today = new(2026, 8, 18);

    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _employeeId = Guid.NewGuid();
    private readonly Guid _legalEntityId = Guid.NewGuid();
    private readonly Mock<IEmployeeAuthorityResolver> _authority = new();
    private readonly Mock<ILeaveRequestRepository> _requests = new();
    private readonly Mock<IPermissionRepository> _permissions = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<IDateTimeProvider> _clock = new();

    public LeaveApproverResolverTests()
    {
        _clock.SetupGet(x => x.Today).Returns(Today);
        _clock.SetupGet(x => x.UtcNow).Returns(new DateTimeOffset(2026, 8, 18, 9, 0, 0, TimeSpan.Zero));
        _employees.Setup(x => x.GetByIdAsync(_tenantId, _employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = _employeeId, TenantId = _tenantId, LegalEntityId = _legalEntityId });
        _authority.Setup(x => x.ResolveApproverAsync(It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeApprovalRoute>.UnprocessableEntity("No eligible approver was found for this employee and action."));
        _requests.Setup(x => x.ListActiveDelegatesAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _permissions.Setup(x => x.ListUserIdsWithPermissionCodeAsync(_tenantId, It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _employees.Setup(x => x.GetByUserIdsAsync(_tenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
    }

    private LeaveApproverResolver CreateResolver() => new(
        _authority.Object, _requests.Object, _permissions.Object, _employees.Object, _clock.Object,
        new LeaveApproverDirectory(_permissions.Object, _employees.Object, _clock.Object), Options.Create(new LeaveRequestOptions()));

    /// <summary>Null is the usual approver, an id a named person.</summary>
    private Task<LeaveApproverResolution> ResolveAsync(params Guid?[] steps) =>
        CreateResolver().ResolveAsync(_tenantId, _employeeId, Today, Today, steps.Select((id, i) => new LeavePolicyVersionApprover
        {
            SequenceOrder = i + 1, EmployeeId = id, Kind = id is null ? LeavePolicyApproverKinds.Usual : LeavePolicyApproverKinds.Person,
        }).ToList());

    private void SetDelegates(params LeaveApprovalDelegateRow[] rows) =>
        _requests.Setup(x => x.ListActiveDelegatesAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(rows);

    [Fact]
    public async Task Steps_become_the_usual_approver_and_the_named_people_in_order()
    {
        var manager = Guid.NewGuid();
        var maya = NewEmployee("HR-001");
        SetAuthorityApprover(manager);
        SetHrEmployees(maya);

        var result = await ResolveAsync(null, maya.Id);

        result.Approvers.Select(a => (a.ApproverEmployeeId, a.SequenceOrder)).Should().Equal((manager, 1), (maya.Id, 2));
    }

    [Fact]
    public async Task Someone_who_is_both_the_usual_and_a_named_approver_decides_once_in_the_earlier_place()
    {
        var maya = NewEmployee("HR-001");
        var ravi = NewEmployee("HR-002");
        SetAuthorityApprover(maya.Id);
        SetHrEmployees(maya, ravi);

        var result = await ResolveAsync(null, ravi.Id, maya.Id);

        result.Approvers.Select(a => (a.ApproverEmployeeId, a.SequenceOrder)).Should().Equal((maya.Id, 1), (ravi.Id, 2));
    }

    [Fact]
    public async Task A_delegate_who_is_also_a_named_approver_decides_once()
    {
        var maya = NewEmployee("HR-001");
        var ravi = NewEmployee("HR-002");
        SetHrEmployees(maya, ravi);
        SetDelegates(new LeaveApprovalDelegateRow(maya.Id, ravi.Id));

        var result = await ResolveAsync(maya.Id, ravi.Id);

        var row = result.Approvers.Should().ContainSingle().Subject;
        (row.ApproverEmployeeId, row.DelegatedFromApproverId, row.SequenceOrder).Should().Be((ravi.Id, maya.Id, 1));
    }

    [Fact]
    public async Task The_requester_never_approves_their_own_time_off()
    {
        var maya = NewEmployee("HR-002");
        SetHrEmployees(NewEmployee("HR-001", id: _employeeId), maya);

        var result = await ResolveAsync(_employeeId, maya.Id);

        result.Approvers.Should().ContainSingle(a => a.ApproverEmployeeId == maya.Id && a.SequenceOrder == 1);
    }

    [Fact]
    public async Task A_policy_that_names_only_the_requester_uses_their_usual_approver()
    {
        var manager = Guid.NewGuid();
        SetAuthorityApprover(manager);
        SetHrEmployees(NewEmployee("HR-001", id: _employeeId));

        (await ResolveAsync(_employeeId)).Approvers.Should().ContainSingle(a => a.ApproverEmployeeId == manager);
    }

    [Fact]
    public async Task Hr_stands_in_for_a_named_person_who_left_or_lost_the_permission()
    {
        var left = NewEmployee("HR-001", terminationDate: Today.AddDays(-1));
        var hr = NewEmployee("HR-002");
        SetHrEmployees(left, hr);

        (await ResolveAsync(left.Id)).Approvers.Should().ContainSingle(a => a.ApproverEmployeeId == hr.Id);
        (await ResolveAsync(Guid.NewGuid())).Approvers.Should().ContainSingle(a => a.ApproverEmployeeId == hr.Id);
    }

    [Fact]
    public async Task Many_people_at_once_get_the_same_approvers_as_one_by_one()
    {
        var manager = Guid.NewGuid();
        var maya = NewEmployee("HR-001");
        var ravi = NewEmployee("HR-002");
        var secondCompany = Guid.NewGuid();
        SetHrEmployees(maya, ravi);
        SetDelegates(new LeaveApprovalDelegateRow(maya.Id, ravi.Id));
        Employee Person(Guid? company) => new() { Id = Guid.NewGuid(), TenantId = _tenantId, LegalEntityId = company };
        var managed = Person(_legalEntityId);
        var alone = Person(secondCompany);
        var noCompany = Person(null);
        maya.LegalEntityId = _legalEntityId;
        LeavePolicyVersionApprover Step(int order, Guid? id) => new()
        {
            SequenceOrder = order, EmployeeId = id, Kind = id is null ? LeavePolicyApproverKinds.Usual : LeavePolicyApproverKinds.Person,
        };
        var questions = new List<LeaveApproverQuestion>
        {
            new(managed, [Step(1, null), Step(2, ravi.Id), Step(3, maya.Id)]), // Maya's delegate is on the policy too
            new(alone, [Step(1, Guid.NewGuid()), Step(2, null)]),              // someone who can no longer approve
            new(noCompany, []),
            new(maya, [Step(1, maya.Id), Step(2, null)]),                      // names herself
        };
        EmployeeApprovalRoute Route() => new(
            manager, Guid.NewGuid(), Guid.NewGuid(), LeaveApproverResolver.ApprovePermission,
            EmployeeAuthorityPurpose.TimeOffApproval, EmployeeApprovalRouteSource.PositionCoverage, 1, FromReportingStructure: true);
        _employees.Setup(x => x.GetByIdAsync(_tenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid id, CancellationToken _) => questions.Single(q => q.Employee.Id == id).Employee);
        _authority.Setup(x => x.ResolveApproverAsync(It.Is<EmployeeApprovalRouteRequest>(r => r.LegalEntityId == _legalEntityId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeApprovalRoute>.Success(Route()));
        _authority.Setup(x => x.ResolveApproversAsync(It.IsAny<EmployeeApprovalRoutesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((EmployeeApprovalRoutesRequest r, CancellationToken _) =>
                r.LegalEntityId == _legalEntityId ? r.SubjectEmployeeIds.ToDictionary(id => id, _ => Route()) : []);

        var many = await CreateResolver().ResolveManyAsync(_tenantId, questions, Today, Today);

        foreach (var question in questions)
        {
            var single = await CreateResolver().ResolveAsync(_tenantId, question.Employee.Id, Today, Today, question.Steps);
            many[question.Employee.Id].Approvers.Should().Equal(single.Approvers);
        }
        many[managed.Id].Approvers.Select(a => (a.ApproverEmployeeId, a.Reason)).Should().Equal(
            (manager, LeaveApproverReasons.Manager), (ravi.Id, LeaveApproverReasons.Named));
        many[alone.Id].Approvers.Should().ContainSingle().Which.Reason.Should().Be(LeaveApproverReasons.HrForNamed);
        many[noCompany.Id].Approvers.Should().ContainSingle().Which.Reason.Should().Be(LeaveApproverReasons.HrNoApprover);
        many[maya.Id].Approvers.Should().ContainSingle(a => a.ApproverEmployeeId == manager);
    }

    [Fact]
    public async Task When_the_named_person_lapsed_and_HR_is_the_requester_the_manager_approves_in_both_lookups()
    {
        var manager = Guid.NewGuid();
        var maya = NewEmployee("HR-001"); // the only person in HR
        maya.LegalEntityId = _legalEntityId;
        SetHrEmployees(maya);
        var steps = new[] { new LeavePolicyVersionApprover { SequenceOrder = 1, EmployeeId = Guid.NewGuid(), Kind = LeavePolicyApproverKinds.Person } };
        var route = new EmployeeApprovalRoute(
            manager, Guid.NewGuid(), Guid.NewGuid(), LeaveApproverResolver.ApprovePermission,
            EmployeeAuthorityPurpose.TimeOffApproval, EmployeeApprovalRouteSource.ReportingLine, null);
        _employees.Setup(x => x.GetByIdAsync(_tenantId, maya.Id, It.IsAny<CancellationToken>())).ReturnsAsync(maya);
        _authority.Setup(x => x.ResolveApproverAsync(It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeApprovalRoute>.Success(route));
        _authority.Setup(x => x.ResolveApproversAsync(It.IsAny<EmployeeApprovalRoutesRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, EmployeeApprovalRoute> { [maya.Id] = route });

        var single = await CreateResolver().ResolveAsync(_tenantId, maya.Id, Today, Today, steps);
        var many = await CreateResolver().ResolveManyAsync(_tenantId, [new(maya, steps)], Today, Today);

        single.Approvers.Should().ContainSingle().Which.ApproverEmployeeId.Should().Be(manager);
        many[maya.Id].Approvers.Should().Equal(single.Approvers);
    }

    private void SetAuthorityApprover(Guid approverEmployeeId) =>
        _authority.Setup(x => x.ResolveApproverAsync(It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeApprovalRoute>.Success(new EmployeeApprovalRoute(
                approverEmployeeId, Guid.NewGuid(), Guid.NewGuid(), LeaveApproverResolver.ApprovePermission,
                EmployeeAuthorityPurpose.TimeOffApproval, EmployeeApprovalRouteSource.ReportingLine, null)));

    /// <summary>Grants leave:manage and leave:approve to the given employees' users and makes
    /// them resolvable as employees in the tenant.</summary>
    private void SetHrEmployees(params Employee[] hr)
    {
        var userIds = hr.Select(e => e.UserId).ToList();
        _permissions.Setup(x => x.ListUserIdsWithPermissionCodeAsync(_tenantId, LeaveApproverResolver.HrFallbackPermission, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(userIds);
        _permissions.Setup(x => x.ListUserIdsWithPermissionCodeAsync(_tenantId, LeaveApproverResolver.ApprovePermission, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(userIds);
        _employees.Setup(x => x.GetByUserIdsAsync(_tenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyList<Guid> ids, CancellationToken _) => hr.Where(e => ids.Contains(e.UserId)).ToList());
    }

    private Employee NewEmployee(string number, Guid? id = null, DateOnly? terminationDate = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        TenantId = _tenantId,
        UserId = Guid.NewGuid(),
        EmployeeNumber = number,
        TerminationDate = terminationDate
    };

    [Fact]
    public async Task ResolveAsync_UsesEmployeeAuthorityRouteAsFirstApprover()
    {
        var approverId = Guid.NewGuid();
        SetAuthorityApprover(approverId);
        SetHrEmployees(NewEmployee("HR-001"));

        var result = await ResolveAsync();

        var row = result.Approvers.Should().ContainSingle().Subject;
        row.ApproverEmployeeId.Should().Be(approverId);
        row.SequenceOrder.Should().Be(1);
        row.DelegatedFromApproverId.Should().BeNull();
    }

    [Fact]
    public async Task ResolveAsync_AsksAuthorityForTimeOffApprovalInTheEmployeesLegalEntity()
    {
        SetAuthorityApprover(Guid.NewGuid());

        await ResolveAsync();

        _authority.Verify(x => x.ResolveApproverAsync(
            It.Is<EmployeeApprovalRouteRequest>(r =>
                r.SubjectEmployeeId == _employeeId &&
                r.LegalEntityId == _legalEntityId &&
                r.RequiredPermission == "leave:approve" &&
                r.Purpose == EmployeeAuthorityPurpose.TimeOffApproval),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ResolveAsync_AppliesActiveDelegation()
    {
        var approverId = Guid.NewGuid();
        var delegateId = Guid.NewGuid();
        SetAuthorityApprover(approverId);
        _requests.Setup(x => x.ListActiveDelegatesAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LeaveApprovalDelegateRow(approverId, delegateId)]);

        var result = await ResolveAsync();

        var row = result.Approvers.Should().ContainSingle().Subject;
        row.ApproverEmployeeId.Should().Be(delegateId);
        row.DelegatedFromApproverId.Should().Be(approverId);
    }

    [Fact]
    public async Task ResolveAsync_NoAuthorityRoute_RoutesToHrManager()
    {
        var hr = NewEmployee("HR-001");
        SetHrEmployees(hr);

        var result = await ResolveAsync();

        var row = result.Approvers.Should().ContainSingle().Subject;
        row.ApproverEmployeeId.Should().Be(hr.Id);
        row.SequenceOrder.Should().Be(1);
        row.DelegatedFromApproverId.Should().BeNull();
    }

    [Fact]
    public async Task ResolveAsync_EmployeeWithoutLegalEntity_SkipsAuthorityAndRoutesToHrManager()
    {
        _employees.Setup(x => x.GetByIdAsync(_tenantId, _employeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = _employeeId, TenantId = _tenantId, LegalEntityId = null });
        var hr = NewEmployee("HR-001");
        SetHrEmployees(hr);

        var result = await ResolveAsync();

        result.Approvers.Should().ContainSingle().Which.ApproverEmployeeId.Should().Be(hr.Id);
        _authority.Verify(x => x.ResolveApproverAsync(It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ResolveAsync_MultipleHrManagers_PicksOneByLowestEmployeeNumber()
    {
        // The policy's approval mode is read live, so several fallback rows under all_must_approve
        // would make every HR user approve. A single deterministic approver avoids that.
        var second = NewEmployee("DAPI-0030");
        var first = NewEmployee("DAPI-0025");
        SetHrEmployees(second, first);

        var result = await ResolveAsync();

        result.Approvers.Should().ContainSingle().Which.ApproverEmployeeId.Should().Be(first.Id);
    }

    [Fact]
    public async Task ResolveAsync_RequesterIsTheOnlyHrManager_ReturnsEmpty()
    {
        SetHrEmployees(NewEmployee("HR-001", id: _employeeId));

        var result = await ResolveAsync();

        result.Approvers.Should().BeEmpty();
    }

    [Fact]
    public async Task ResolveAsync_SkipsTerminatedHrManagers()
    {
        var terminated = NewEmployee("HR-001", terminationDate: Today.AddDays(-1));
        var active = NewEmployee("HR-002");
        SetHrEmployees(terminated, active);

        var result = await ResolveAsync();

        result.Approvers.Should().ContainSingle().Which.ApproverEmployeeId.Should().Be(active.Id);
    }

    [Fact]
    public async Task ResolveAsync_RequiresBothManageAndApprovePermissions()
    {
        // The approve endpoints are gated on leave:approve, so an HR user without it would be
        // assigned a request they get a 403 on.
        var manageOnly = NewEmployee("HR-001");
        var both = NewEmployee("HR-002");
        _permissions.Setup(x => x.ListUserIdsWithPermissionCodeAsync(_tenantId, LeaveApproverResolver.HrFallbackPermission, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([manageOnly.UserId, both.UserId]);
        _permissions.Setup(x => x.ListUserIdsWithPermissionCodeAsync(_tenantId, LeaveApproverResolver.ApprovePermission, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([both.UserId]);
        _employees.Setup(x => x.GetByUserIdsAsync(_tenantId, It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyList<Guid> ids, CancellationToken _) =>
                new[] { manageOnly, both }.Where(e => ids.Contains(e.UserId)).ToList());

        var result = await ResolveAsync();

        result.Approvers.Should().ContainSingle().Which.ApproverEmployeeId.Should().Be(both.Id);
    }

    [Fact]
    public async Task ResolveAsync_HrFallbackAppliesActiveDelegation()
    {
        var hr = NewEmployee("HR-001");
        var delegateId = Guid.NewGuid();
        SetHrEmployees(hr);
        _requests.Setup(x => x.ListActiveDelegatesAsync(_tenantId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new LeaveApprovalDelegateRow(hr.Id, delegateId)]);

        var result = await ResolveAsync();

        var row = result.Approvers.Should().ContainSingle().Subject;
        row.ApproverEmployeeId.Should().Be(delegateId);
        row.DelegatedFromApproverId.Should().Be(hr.Id);
    }

    [Fact]
    public async Task ResolveAsync_NoAuthorityRouteAndNoHrManager_ReturnsEmpty()
    {
        var result = await ResolveAsync();

        result.Approvers.Should().BeEmpty();
    }
}
