using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Approval.Commands;
using ONEVO.Application.Features.Leave.Approval.Queries;
using ONEVO.Application.Features.Leave.Cancellation.Commands;
using ONEVO.Application.Features.Leave.Covering;
using ONEVO.Application.Features.Leave.Request.Commands.SubmitLeaveRequest;
using ONEVO.Domain.Features.InfrastructureModule.Entities;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Policy.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Tests.Integration.MyTeam;
using ONEVO.Tests.Integration.Support;
using Xunit;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>Task cover through the app's own services and the real commands: a hook that is missing, misplaced or not
/// registered fails here. It is Monday 4 January 2027; Arjun has a task due on the 6th and Lead approves.</summary>
[Collection(WebApplicationFactoryCollection.Name)]
public sealed class TaskCoverHandlersIntegrationTests : IAsyncLifetime
{
    private static readonly DateOnly First = new(2027, 1, 5), Due = new(2027, 1, 6), Last = new(2027, 1, 7);

    private sealed class Clock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2027, 1, 4, 8, 0, 0, TimeSpan.Zero);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow.UtcDateTime);
    }

    private sealed class SignedIn : ICurrentUser
    {
        public Guid UserId { get; set; }
        public Guid TenantId { get; set; }
        public string Email => "someone@task-cover-test.onevo.dev";
        public IReadOnlyList<string> Permissions => [];
        public bool HasPermission(string permission) => true;
        public bool IsAuthenticated => true;
    }

    private readonly Clock _clock = new();
    private readonly SignedIn _user = new();
    private MyTeamDb _helper = null!;
    private IntegrationTestEnvironmentScope _environment = null!;
    private ApiBootTestFactory _boot = null!;
    private WebApplicationFactory<Program> _app = null!;
    private Guid _arjun, _nimal, _lead, _task, _approved, _automatic;

    public async Task InitializeAsync()
    {
        _helper = await MyTeamDb.CreateAsync();
        _environment = new IntegrationTestEnvironmentScope(_helper.ConnectionString);
        _boot = new ApiBootTestFactory(_helper.ConnectionString);
        _app = _boot.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<ICurrentUser>();
            services.AddScoped<ICurrentUser>(_ => _user);
            services.RemoveAll<IDateTimeProvider>();
            services.AddSingleton<IDateTimeProvider>(_clock);
        }));

        await using var db = _helper.NewContext();
        _arjun = _helper.AddEmployee(db, lastName: "Arjun").Id;
        _nimal = _helper.AddEmployee(db, lastName: "Nimal").Id;
        _lead = _helper.AddEmployee(db, lastName: "Lead").Id;
        _helper.GrantPermission(db, db.Employees.Local.Single(e => e.Id == _lead).UserId, "leave:approve");
        var (project, root) = _helper.AddProject(db, _lead);
        _task = _helper.AddTask(db, project, root, _helper.AddStatus(db, project, marksComplete: false), 0, Due, assigneeEmployeeId: _arjun).Id;
        _approved = AddPolicy(db, LeaveApprovalModes.InOrder, _lead);
        _automatic = AddPolicy(db, LeaveApprovalModes.None, null);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
        await _boot.DisposeAsync();
        await _environment.DisposeAsync();
    }

    private Guid AddPolicy(ApplicationDbContext db, string mode, Guid? approver)
    {
        var (tenant, start) = (_helper.TenantId, new DateOnly(2026, 1, 1));
        var type = _helper.AddLeaveType(db);
        db.LeaveTypes.Local.Single(t => t.Id == type).Name = mode; // names are unique
        var policy = new LeavePolicy { Id = Guid.NewGuid(), TenantId = tenant, LeaveTypeId = type, Name = $"Policy {Guid.NewGuid():N}" };
        var version = new LeavePolicyVersion
        {
            Id = Guid.NewGuid(), TenantId = tenant, LeavePolicyId = policy.Id, VersionNumber = 1, EffectiveFrom = start,
            AmountHours = 160m, ApprovalMode = mode,
        };
        db.AddRange(policy, version, new LeavePolicyAssignment
        {
            Id = Guid.NewGuid(), TenantId = tenant, LeavePolicyId = policy.Id, LeaveTypeId = type,
            TargetKind = LeavePolicyTargetKinds.LegalEntity, TargetId = _helper.LegalEntityId, EffectiveFrom = start,
        });
        if (approver is { } person)
            db.Add(new LeavePolicyVersionApprover
            {
                Id = Guid.NewGuid(), TenantId = tenant, LeavePolicyVersionId = version.Id, SequenceOrder = 1,
                Kind = LeavePolicyApproverKinds.Person, EmployeeId = person,
            });
        return type;
    }

    private async Task<T> SendAsync<T>(Guid employeeId, IRequest<T> command)
    {
        (_user.TenantId, _user.UserId) = (_helper.TenantId, _helper.UserIdOf(employeeId));
        await using var scope = _app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContextAccessor>().Resolve(
            new TenantRegistryEntry(_helper.TenantId, "my-team", TenantStatus.Active, PlanCode: null));
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(command);
    }

    private SubmitLeaveRequestCommand Submit(Guid type, TaskCoverChoice? cover, Guid? onBehalfOf = null) => new(
        onBehalfOf, type, new DateTimeOffset(First, new TimeOnly(9, 0), TimeSpan.Zero), new DateTimeOffset(Last, new TimeOnly(17, 0), TimeSpan.Zero),
        "Family", [], onBehalfOf is not null, cover);

    private TaskCoverChoice Nimal => new([new TaskCoverPick(_nimal, [_task])]);

    private async Task<Guid> SubmittedAsync(Guid type)
    {
        var sent = await SendAsync(_arjun, Submit(type, Nimal));
        sent.Error.Should().BeNull();
        return (await CoverAsync()).LeaveRequestId;
    }

    private async Task<LeaveTaskCover> CoverAsync()
    {
        await using var db = _helper.NewTenantContext();
        return await db.LeaveTaskCovers.AsNoTracking().SingleAsync();
    }

    [Fact]
    public async Task Sending_needs_cover_saves_it_and_shows_it_to_the_approver_and_a_rejection_closes_it()
    {
        (await SendAsync(_arjun, Submit(_approved, null))).Error.Should().Be(TaskCoverMessages.PickSomeone);
        var requestId = await SubmittedAsync(_approved);
        (await CoverAsync()).Status.Should().Be(LeaveTaskCoverStatuses.Pending);

        var shown = await SendAsync(_lead, new GetLeaveApprovalDetailQuery(requestId));
        shown.Error.Should().BeNull();
        shown.Value!.TaskCover!.Single().Value.Should().Be("Team Nimal, 1 task: waiting for an answer");

        (await SendAsync(_lead, new RejectLeaveRequestCommand(requestId, "Busy week"))).Error.Should().BeNull();
        (await CoverAsync()).Status.Should().Be(LeaveTaskCoverStatuses.Closed);
    }

    [Fact]
    public async Task Cancelling_while_waiting_closes_it()
    {
        var requestId = await SubmittedAsync(_approved);
        (await SendAsync(_arjun, new CancelLeaveRequestCommand(requestId, "Plans changed", null, null))).Error.Should().BeNull();
        (await CoverAsync()).Status.Should().Be(LeaveTaskCoverStatuses.Closed);
    }

    [Fact]
    public async Task Coming_back_early_shortens_it()
    {
        var requestId = await SubmittedAsync(_approved);
        (await SendAsync(_lead, new ApproveLeaveRequestCommand(requestId, null))).Error.Should().BeNull();
        _clock.UtcNow = new DateTimeOffset(2027, 1, 6, 8, 0, 0, TimeSpan.Zero);
        (await SendAsync(_arjun, new CancelLeaveRequestCommand(requestId, "Back early", Last, null))).Error.Should().BeNull();
        var cover = await CoverAsync();
        (cover.Status, cover.ToDate).Should().Be((LeaveTaskCoverStatuses.Pending, Due));
    }

    [Fact]
    public async Task Time_off_that_needs_no_approval_still_asks_for_cover()
    {
        await SubmittedAsync(_automatic);
        (await CoverAsync()).Status.Should().Be(LeaveTaskCoverStatuses.Pending);
        await using var db = _helper.NewTenantContext();
        (await db.LeaveRequests.SingleAsync()).Status.Should().Be(LeaveRequestStatuses.Approved);
    }

    [Fact]
    public async Task HR_can_send_it_for_someone_and_that_person_picks_cover_afterwards()
    {
        (await SendAsync(_lead, Submit(_approved, null, onBehalfOf: _arjun))).Error.Should().BeNull();
        Guid requestId;
        await using (var db = _helper.NewTenantContext())
            requestId = (await db.LeaveRequests.SingleAsync()).Id;
        (await SendAsync(_arjun, new GetTaskCoverOptionsQuery(default, default, requestId))).Value!.Tasks.Single().TaskId.Should().Be(_task);
        (await SendAsync(_arjun, new ChooseTaskCoverCommand(requestId, Nimal.Picks!))).Error.Should().BeNull();
        (await CoverAsync()).CoverEmployeeId.Should().Be(_nimal);
    }
}
