using FluentAssertions;
using Microsoft.Extensions.Options;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Services;
using ONEVO.Application.Features.Leave.Policy.DTOs.Responses;
using ONEVO.Application.Features.Leave.Policy.Queries.GetLeaveApproverMap;
using ONEVO.Application.Features.Leave.Policy.Services;
using ONEVO.Application.Features.Leave.Request.Options;
using ONEVO.Application.Features.Leave.Request.Services;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories;
using ONEVO.Infrastructure.Persistence.Repositories.Auth.Login;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Policy;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Request;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Type;
using ONEVO.Infrastructure.Persistence.Repositories.OrgStructure;
using ONEVO.Tests.Integration.CoreHr;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;
using CommonEfEmployeeRepository = ONEVO.Infrastructure.Persistence.Repositories.EfEmployeeRepository;
using ProfileEfEmployeeRepository = ONEVO.Infrastructure.Persistence.Repositories.CoreHr.EfEmployeeRepository;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>The "Who approves" map on SQL Server: it must say exactly what a real request would do.</summary>
public sealed class LeaveApproverMapIntegrationTests
{
    private sealed class Clock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = DateTimeOffset.UtcNow;
        public DateOnly Today => DateOnly.FromDateTime(UtcNow.UtcDateTime);
    }

    private static (LeaveApproverResolver Resolver, GetLeaveApproverMapQueryHandler Map) Build(ApplicationDbContext db, Guid tenantId)
    {
        var clock = new Clock();
        var user = new BackgroundTenantUser(tenantId);
        var employees = new CommonEfEmployeeRepository(db);
        var profiles = new ProfileEfEmployeeRepository(db);
        var permissions = new EfPermissionRepository(db);
        var directory = new LeaveApproverDirectory(permissions, employees, clock);
        var authority = new EmployeeAuthorityResolver(
            user, clock, profiles, PositionAssignmentRepositoryTestSupport.CreateRepository(db), new EfPositionRepository(db),
            PositionAssignmentRepositoryTestSupport.CreateClosureRepository(db), new EfDepartmentRepository(db), permissions);
        var resolver = new LeaveApproverResolver(
            authority, new EfLeaveRequestRepository(db, clock), permissions, employees, clock, directory, Options.Create(new LeaveRequestOptions()));
        return (resolver, new GetLeaveApproverMapQueryHandler(
            new EfLeaveTypeRepository(db), new LeavePolicyResolver(new EfLeavePolicyResolutionRepository(db)), resolver, directory,
            employees, profiles, new EfEntityAssetRepository(db), user, clock));
    }

    [Fact]
    public async Task The_map_says_what_a_real_request_of_each_person_would_do()
    {
        var helper = await MyTeamDb.CreateAsync();
        Guid leaveTypeId, versionId, head, hr, gone;
        await using (var db = helper.NewContext())
        {
            leaveTypeId = helper.AddLeaveType(db);
            var department = helper.AddDepartment(db);
            head = Holder(helper, db, out var headPosition, "leave:approve");
            hr = Holder(helper, db, out _, "leave:approve", "leave:manage");
            gone = helper.AddEmployee(db).Id; // named on the policy but has no permission
            helper.AddCoverage(db, headPosition, ManagementCoverageRecord.TargetDepartment, coveredDepartmentId: department);
            foreach (var _ in Enumerable.Range(0, 3))
                helper.AddEmployee(db, department);
            helper.AddEmployee(db); // no head, no manager: HR

            var policy = new LeavePolicy { Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveTypeId = leaveTypeId, Name = "Annual - standard" };
            versionId = Guid.NewGuid();
            db.AddRange(
                policy,
                new LeavePolicyVersion
                {
                    Id = versionId, TenantId = helper.TenantId, LeavePolicyId = policy.Id, VersionNumber = 1, EffectiveFrom = new DateOnly(2020, 1, 1),
                    AmountHours = 8m, AmountPeriod = LeaveAmountPeriods.Month, EligibleFrom = LeaveEligibility.Immediately, MinRequestHours = 1m,
                    ApprovalMode = LeaveApprovalModes.InOrder,
                },
                Step(1, null), Step(2, gone),
                new LeavePolicyAssignment
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, LeavePolicyId = policy.Id, LeaveTypeId = leaveTypeId,
                    TargetKind = "legal_entity", TargetId = helper.LegalEntityId, EffectiveFrom = new DateOnly(2020, 1, 1),
                });
            await db.SaveChangesAsync();

            LeavePolicyVersionApprover Step(int order, Guid? person) => new()
            {
                Id = Guid.NewGuid(), TenantId = helper.TenantId, LeavePolicyVersionId = versionId, SequenceOrder = order, EmployeeId = person,
                Kind = person is null ? LeavePolicyApproverKinds.Usual : LeavePolicyApproverKinds.Person,
            };
        }

        await using var tenantDb = helper.NewTenantContext();
        var (resolver, handler) = Build(tenantDb, helper.TenantId);
        var map = (await handler.Handle(new GetLeaveApproverMapQuery(leaveTypeId), CancellationToken.None)).Value!;

        map.Routes.Should().HaveCount(7).And.OnlyContain(r => r.Outcome == LeaveApproverMapOutcomes.Approvers || r.EmployeeId == hr);
        var steps = await new EfLeavePolicyRepository(tenantDb).ListApproversAsync(helper.TenantId, [versionId]);
        var today = new Clock().Today;
        foreach (var route in map.Routes)
        {
            var real = await resolver.ResolveAsync(helper.TenantId, route.EmployeeId, today, today, steps);
            route.Approvers.Select(a => (a.EmployeeId, a.Reason, a.CoversForEmployeeId))
                .Should().Equal(real.Approvers.Select(a => (a.ApproverEmployeeId, a.Reason, a.DelegatedFromApproverId)));
        }
        map.Routes.Count(r => r.Approvers.Any(a => a.EmployeeId == head && a.Reason == LeaveApproverReasons.DepartmentOwner)).Should().Be(3);
        map.Routes.Where(r => r.EmployeeId != gone).Should().OnlyContain(r => r.CanNoLongerApprove.SequenceEqual(new[] { gone }));
        map.People.Where(p => p.CanApprove).Select(p => p.EmployeeId).Should().BeEquivalentTo([head, hr]);
    }

    [Fact] // SQL Server allows 2,100 parameters in one query
    public async Task A_company_of_thousands_does_not_hit_the_parameter_limit()
    {
        var helper = await MyTeamDb.CreateAsync();
        await using var db = helper.NewTenantContext();
        var ids = Enumerable.Range(0, 2500).Select(_ => Guid.NewGuid()).ToList();
        var clock = new Clock();

        (await new LeavePolicyResolver(new EfLeavePolicyResolutionRepository(db)).ResolveForEmployeesAsync(helper.TenantId, ids, clock.Today, CancellationToken.None)).Should().NotBeNull();
        (await new ProfileEfEmployeeRepository(db).ListPositionNamesAsync(helper.TenantId, ids, CancellationToken.None)).Should().BeEmpty();
        (await new EfEntityAssetRepository(db).GetPrimaryFileIdsByOwnerAsync(helper.TenantId, "employee", ids, "avatar")).Should().BeEmpty();
        (await new CommonEfEmployeeRepository(db).ListByIdsAsync(helper.TenantId, ids, CancellationToken.None)).Should().BeEmpty();
        (await new EfLeaveRequestRepository(db, clock).ListActiveDelegatesAsync(helper.TenantId, ids, clock.Today, clock.Today)).Should().BeEmpty();
    }

    private static Guid Holder(MyTeamDb helper, ApplicationDbContext db, out Guid positionId, params string[] permissions)
    {
        var person = helper.AddEmployee(db);
        positionId = helper.AddPositionHeldBy(db, person.Id);
        foreach (var permission in permissions)
            helper.GrantPermission(db, person.UserId, permission);
        return person.Id;
    }
}
