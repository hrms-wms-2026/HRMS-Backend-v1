using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Inbox.Contracts;
using ONEVO.Application.Features.Inbox.Services;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Leave.Covering;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.Leave.Common;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Covering;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Request;
using ONEVO.Infrastructure.Persistence.Repositories.OrgStructure;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;
using CommonEfEmployeeRepository = ONEVO.Infrastructure.Persistence.Repositories.EfEmployeeRepository;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>The task cover rules on SQL Server. Arjun is away 5 to 7 January 2027 with two tasks due; it is 2 January.</summary>
public sealed class TaskCoverServiceIntegrationTests
{
    private static readonly DateOnly From = new(2027, 1, 5), To = new(2027, 1, 7);

    private sealed class Clock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow.UtcDateTime);
    }

    private sealed class NoSchedules : IEmployeeWorkScheduleProvider
    {
        public Task<EmployeeWorkScheduleLookup> LoadAsync(Guid tenantId, IReadOnlyCollection<Guid> employeeIds, DateOnly upTo, CancellationToken ct)
            => Task.FromResult(EmployeeWorkScheduleLookup.Empty);
    }

    private sealed class Sent : INotificationDispatcher
    {
        public List<(Guid UserId, string Template, string Message, Guid? Related)> Messages { get; } = [];
        public Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToTenantAsync(Guid tenantId, string eventName, object payload, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendToGroupAsync(string groupName, string eventName, object payload, CancellationToken ct = default) => Task.CompletedTask;
        public Task SendTemplatedAsync(Guid tenantId, Guid recipientUserId, string templateCode, IReadOnlyDictionary<string, string> placeholders,
            string? relatedEntityType = null, Guid? relatedEntityId = null, CancellationToken ct = default)
        {
            Messages.Add((recipientUserId, templateCode, placeholders["message"], relatedEntityId));
            return Task.CompletedTask;
        }
    }

    private sealed class Refreshes : IInboxChangeNotifier
    {
        public List<(Guid EmployeeId, ItemRef Item)> Sent { get; } = [];
        public Task EnqueueAsync(Guid tenantId, IEnumerable<Guid> employeeIds, ItemRef item, CancellationToken ct = default)
        {
            Sent.AddRange(employeeIds.Select(id => (id, item)));
            return Task.CompletedTask;
        }
    }

    private sealed class World(MyTeamDb helper)
    {
        public Clock Clock { get; } = new();
        public Refreshes Refreshes { get; } = new();
        public MyTeamDb Helper => helper;
        public Guid Arjun, Nimal, Sara, Lead, Task1, Task2, LeaveType, RequestId;
        public Sent Sent { get; } = new();

        public TaskCoverService Service(ApplicationDbContext db) => new(
            new EfTaskCoverRepository(db), new CommonEfEmployeeRepository(db), new EfLeaveRequestRepository(db, Clock),
            new TimeOffPeriodReader(new EfLegalEntityRepository(db), new NoSchedules(), Clock), Sent, Clock, Refreshes);

        public async Task<T> RunAsync<T>(Func<TaskCoverService, ApplicationDbContext, Task<T>> act)
        {
            await using var db = helper.NewTenantContext();
            var result = await act(Service(db), db);
            await db.SaveChangesAsync();
            return result;
        }

        /// <summary>What sending the request does: check the choice, then save it.</summary>
        public Task<string?> ChooseAsync(Guid requestId, TaskCoverChoice? choice, bool required = true) => RunAsync(async (service, db) =>
        {
            var request = await db.LeaveRequests.SingleAsync(r => r.Id == requestId);
            var owner = await db.Employees.SingleAsync(e => e.Id == request.EmployeeId);
            var plan = await service.PlanAsync(request, owner, choice, required, default);
            if (plan.IsSuccess)
                await service.StageAsync(request, owner, plan.Value!, default);
            return plan.Error;
        });

        public Task<string?> AnswerAsync(Guid coverId, Guid who, bool accept, string? reason = null)
            => RunAsync(async (service, _) => (await service.AnswerAsync(helper.TenantId, coverId, who, accept, reason, default)).Error);

        public Task<bool> OnRequestAsync(Guid requestId, Func<TaskCoverService, LeaveRequest, ONEVO.Domain.Features.CoreHr.Entities.Employee, Task> act)
            => RunAsync(async (service, db) =>
            {
                var request = await db.LeaveRequests.SingleAsync(r => r.Id == requestId);
                await act(service, request, await db.Employees.SingleAsync(e => e.Id == request.EmployeeId));
                return true;
            });

        public async Task<List<LeaveTaskCover>> CoversAsync()
        {
            await using var db = helper.NewTenantContext();
            return await db.LeaveTaskCovers.AsNoTracking().OrderBy(c => c.CreatedAt).ToListAsync();
        }

        public async Task<Guid> AddRequestAsync(Guid employee, DateOnly from, DateOnly to, string status)
        {
            await using var db = helper.NewContext();
            var request = helper.AddApprovedLeave(db, employee, LeaveType, from, to);
            request.Status = status;
            await db.SaveChangesAsync();
            return request.Id;
        }

        public async Task<List<string>> ToldAsync(Guid employee)
        {
            await using var db = helper.NewContext();
            var user = MyTeamDb.UserIdOf(db, employee);
            return Sent.Messages.Where(m => m.UserId == user).Select(m => m.Message).ToList();
        }
    }

    private static async Task<World> CreateAsync()
    {
        var world = new World(await MyTeamDb.CreateAsync());
        await using (var db = world.Helper.NewContext())
        {
            world.Arjun = world.Helper.AddEmployee(db, lastName: "Arjun").Id;
            world.Nimal = world.Helper.AddEmployee(db, lastName: "Nimal").Id;
            world.Sara = world.Helper.AddEmployee(db, lastName: "Sara").Id;
            world.Lead = world.Helper.AddEmployee(db, lastName: "Lead").Id;
            var (project, root) = world.Helper.AddProject(db, world.Lead);
            var open = world.Helper.AddStatus(db, project, marksComplete: false);
            world.Task1 = world.Helper.AddTask(db, project, root, open, 0, From, assigneeEmployeeId: world.Arjun).Id;
            world.Task2 = world.Helper.AddTask(db, project, root, open, 40, To, assigneeEmployeeId: world.Arjun).Id;
            // Not his to hand over: finished, due later, or someone else's.
            world.Helper.AddTask(db, project, root, open, 100, From, assigneeEmployeeId: world.Arjun);
            world.Helper.AddTask(db, project, root, open, 0, To.AddDays(1), assigneeEmployeeId: world.Arjun);
            world.Helper.AddTask(db, project, root, open, 0, From, assigneeEmployeeId: world.Sara);
            world.LeaveType = world.Helper.AddLeaveType(db);
            await db.SaveChangesAsync();
        }
        world.RequestId = await world.AddRequestAsync(world.Arjun, From, To, LeaveRequestStatuses.Pending);
        return world;
    }

    private static TaskCoverChoice Pick(Guid person, params Guid[] tasks) => new([new TaskCoverPick(person, tasks)]);

    private static async Task<(World World, Guid CoverId)> CoveredByNimalAsync()
    {
        var world = await CreateAsync();
        (await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2))).Should().BeNull();
        var coverId = (await world.CoversAsync()).Single().Id;
        (await world.AnswerAsync(coverId, world.Nimal, accept: true)).Should().BeNull();
        await world.OnRequestAsync(world.RequestId, (_, request, _) => { request.Status = LeaveRequestStatuses.Approved; return Task.CompletedTask; });
        return (world, coverId);
    }

    [Fact]
    public async Task Cover_is_needed_for_every_task_unless_a_reason_is_given_or_HR_sends_it()
    {
        var world = await CreateAsync();
        (await world.ChooseAsync(world.RequestId, null)).Should().Be(TaskCoverMessages.PickSomeone);
        (await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1))).Should().Be(TaskCoverMessages.PickSomeone);
        (await world.ChooseAsync(world.RequestId, null, required: false)).Should().BeNull();
        (await world.CoversAsync()).Should().BeEmpty();

        (await world.ChooseAsync(world.RequestId, new TaskCoverChoice(WithoutCoverReason: " I am sick "))).Should().BeNull();
        await world.OnRequestAsync(world.RequestId, async (service, request, owner) =>
        {
            request.NoCoverReason.Should().Be("I am sick");
            (await service.DescribeAsync(request, owner, default)).Select(f => f.Label).Should().Equal("No cover yet", "Why no cover");
        });
    }

    [Fact]
    public async Task People_who_cannot_cover_are_refused()
    {
        var world = await CreateAsync();
        (await world.ChooseAsync(world.RequestId, Pick(world.Arjun, world.Task1, world.Task2))).Should().Be(TaskCoverMessages.NotYourself);
        (await world.ChooseAsync(world.RequestId, Pick(Guid.NewGuid(), world.Task1, world.Task2))).Should().Be(TaskCoverMessages.NotAvailable);
        (await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, Guid.NewGuid()))).Should().Be(TaskCoverMessages.UnknownTask);
        await world.AddRequestAsync(world.Nimal, To, To, LeaveRequestStatuses.Approved);
        (await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2))).Should().Be(TaskCoverMessages.Away);
    }

    [Fact]
    public async Task The_cover_person_is_asked_without_learning_what_kind_of_time_off_it_is()
    {
        var world = await CreateAsync();
        await world.RunAsync(async (_, db) => (await db.LeaveRequests.SingleAsync(r => r.Id == world.RequestId)).Reason = "Private reason");
        await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2));
        var cover = (await world.CoversAsync()).Single();

        var asked = world.Sent.Messages.Single();
        asked.Template.Should().Be(TaskCoverService.AskedTemplate);
        asked.Related.Should().Be(cover.Id, "it opens the cover, never the time off");
        asked.Message.Should().Contain("Team Arjun asks you to cover 2 tasks 5–7 Jan");
        world.Refreshes.Sent.Should().Equal((world.Nimal, InboxRefs.TimeOffCover(cover.Id)));

        await using var db = world.Helper.NewTenantContext();
        var typeName = (await db.LeaveTypes.SingleAsync(t => t.Id == world.LeaveType)).Name;
        var inbox = new TaskCoverInboxSourceProvider(new EfTaskCoverRepository(db), world.Service(db), new CommonEfEmployeeRepository(db), null!, world.Clock,
            new EfTaskCoverReader(db, world.Clock));
        var shown = JsonSerializer.Serialize(new
        {
            List = await inbox.ListAsync(world.Helper.TenantId, new InboxQuery(), world.Nimal, default),
            Detail = await inbox.GetDetailAsync(world.Helper.TenantId, TaskCoverInboxKinds.Cover, cover.Id, world.Nimal, default),
        });
        shown.Should().Contain("accept").And.NotContain("Private reason").And.NotContain(typeName)
            .And.NotContain(world.RequestId.ToString()).And.NotContain(world.LeaveType.ToString());
        (await inbox.CountAsync(world.Helper.TenantId, world.Nimal, default)).PendingReceived.Should().Be(1);
        (await inbox.GetDetailAsync(world.Helper.TenantId, TaskCoverInboxKinds.Cover, cover.Id, world.Sara, default)).Should().BeNull();
        (await world.AnswerAsync(cover.Id, world.Sara, accept: true)).Should().Be(TaskCoverMessages.NotFound);
    }

    [Fact]
    public async Task The_cover_person_opens_the_tasks_from_the_inbox_only_while_the_cover_is_on()
    {
        var (world, coverId) = await CoveredByNimalAsync();
        async Task<bool[]> CanOpenAsync(Guid who)
        {
            await using var db = world.Helper.NewTenantContext();
            var inbox = new TaskCoverInboxSourceProvider(new EfTaskCoverRepository(db), world.Service(db), new CommonEfEmployeeRepository(db), null!, world.Clock,
                new EfTaskCoverReader(db, world.Clock));
            var detail = await inbox.GetDetailAsync(world.Helper.TenantId, TaskCoverInboxKinds.Cover, coverId, who, default);
            return JsonDocument.Parse(detail!.ExtraJson!).RootElement.GetProperty("tasks").EnumerateArray().Select(t => t.GetProperty("canOpen").GetBoolean()).ToArray();
        }
        (await CanOpenAsync(world.Nimal)).Should().Equal(false, false);
        world.Clock.UtcNow = new DateTimeOffset(2027, 1, 5, 9, 0, 0, TimeSpan.Zero);
        (await CanOpenAsync(world.Nimal)).Should().Equal(true, true);
        (await CanOpenAsync(world.Arjun)).Should().Equal(false, false);
        world.Clock.UtcNow = new DateTimeOffset(2027, 1, 8, 9, 0, 0, TimeSpan.Zero);
        (await CanOpenAsync(world.Nimal)).Should().Equal(false, false);
    }

    [Fact]
    public async Task After_a_no_the_tasks_can_be_given_to_someone_else()
    {
        var world = await CreateAsync();
        await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2));
        var cover = (await world.CoversAsync()).Single().Id;
        (await world.AnswerAsync(cover, world.Nimal, accept: false, "Too busy")).Should().BeNull();
        (await world.AnswerAsync(cover, world.Nimal, accept: true)).Should().Be(TaskCoverMessages.AlreadyAnswered);
        (await world.ToldAsync(world.Arjun)).Single().Should().Contain("can't cover 2 tasks").And.Contain("Too busy");

        (await world.ChooseAsync(world.RequestId, Pick(world.Sara, world.Task1, world.Task2))).Should().BeNull();
        await world.OnRequestAsync(world.RequestId, async (service, request, owner) =>
            (await service.DescribeAsync(request, owner, default)).Single().Value.Should().Be("Team Sara, 2 tasks: waiting for an answer"));
    }

    [Fact]
    public async Task Cancelling_or_rejecting_closes_the_ask_and_tells_the_cover_person()
    {
        var world = await CreateAsync();
        await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2));
        await world.OnRequestAsync(world.RequestId, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Rejected;
            return service.EndedAsync(request, owner, default);
        });
        var cover = (await world.CoversAsync()).Single();
        cover.Status.Should().Be(LeaveTaskCoverStatuses.Closed);
        (await world.ToldAsync(world.Nimal)).Last().Should().Contain("doesn't need you to cover");
        (await world.AnswerAsync(cover.Id, world.Nimal, accept: true)).Should().Be(TaskCoverMessages.AlreadyAnswered);
    }

    [Fact]
    public async Task Two_people_cannot_cover_each_other_on_the_same_days()
    {
        var (world, _) = await CoveredByNimalAsync();
        var own = await world.AddRequestAsync(world.Nimal, To, To, LeaveRequestStatuses.Pending);
        var task = await world.RunAsync(async (_, db) =>
        {
            var assignment = await db.TaskAssignments.SingleAsync(a => a.EmployeeId == world.Sara);
            assignment.EmployeeId = world.Nimal;
            (await db.WorkTasks.SingleAsync(t => t.Id == assignment.TaskId)).DueDate = To;
            return assignment.TaskId;
        });
        // He is told he is away; without that, the mutual rule still stops it.
        (await world.ChooseAsync(own, new TaskCoverChoice([new TaskCoverPick(world.Arjun, [task])], WithoutCoverReason: "none")))
            .Should().Be(TaskCoverMessages.Away);
        await world.RunAsync(async (_, db) => (await db.LeaveRequests.SingleAsync(r => r.Id == world.RequestId)).Status = LeaveRequestStatuses.Pending);
        (await world.ChooseAsync(own, new TaskCoverChoice([new TaskCoverPick(world.Arjun, [task])], WithoutCoverReason: "none")))
            .Should().Be(TaskCoverMessages.Mutual);
    }

    [Fact]
    public async Task Time_off_turns_an_unanswered_ask_into_a_no()
    {
        var world = await CreateAsync();
        await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2));
        var own = await world.AddRequestAsync(world.Nimal, To, To, LeaveRequestStatuses.Pending);
        (await world.AnswerAsync((await world.CoversAsync()).Single().Id, world.Nimal, accept: true)).Should().Be(TaskCoverMessages.YouAreAway);
        (await world.ChooseAsync(own, null)).Should().BeNull();
        (await world.CoversAsync()).Single().Status.Should().Be(LeaveTaskCoverStatuses.Declined);
        (await world.ToldAsync(world.Arjun)).Single().Should().Contain("Please pick someone else");
    }

    [Fact]
    public async Task Someone_who_accepted_needs_a_replacement_for_the_clashing_days_only()
    {
        var (world, coverId) = await CoveredByNimalAsync();
        var own = await world.AddRequestAsync(world.Nimal, To, To.AddDays(3), LeaveRequestStatuses.Pending);
        (await world.ChooseAsync(own, null)).Should().Be(TaskCoverMessages.ReplaceYourself);
        (await world.ChooseAsync(own, new TaskCoverChoice(Replacements: [new(coverId, world.Arjun)]))).Should().Be(TaskCoverMessages.Away);
        (await world.ChooseAsync(own, new TaskCoverChoice(Replacements: [new(coverId, world.Sara)]))).Should().BeNull();

        var replacement = (await world.CoversAsync()).Single(c => c.ReplacesCoverId == coverId);
        (replacement.CoverEmployeeId, replacement.LeaveRequestId, replacement.FromDate, replacement.ToDate)
            .Should().Be((world.Sara, world.RequestId, To, To));
        async Task<bool> CanPickAsync()
        {
            var can = false;
            await world.OnRequestAsync(own, async (service, request, owner) => can = await service.HasUncoveredAsync(request, owner, default));
            return can;
        }
        (await CanPickAsync()).Should().BeFalse("Sara was asked");
        (await world.AnswerAsync(replacement.Id, world.Sara, accept: false)).Should().BeNull();
        (await CanPickAsync()).Should().BeTrue("a replacement who says no can be picked again");
        (await world.ToldAsync(world.Nimal)).Last().Should().Contain("pick someone else");
        (await world.ChooseAsync(own, new TaskCoverChoice(Replacements: [new(coverId, world.Sara)]), required: false)).Should().BeNull();
        replacement = (await world.CoversAsync()).Single(c => c.ReplacesCoverId == coverId && c.Status == LeaveTaskCoverStatuses.Pending);
        (await world.AnswerAsync(replacement.Id, world.Sara, accept: true)).Should().BeNull();
        await world.OnRequestAsync(own, async (service, request, owner) =>
        {
            (await service.DescribeAsync(request, owner, default)).Single().Value.Should().Contain("Team Arjun, 2 tasks").And.Contain("Replacement Team Sara: accepted");
            world.Sent.Messages.Clear();
            request.Status = LeaveRequestStatuses.Approved;
            await service.ApprovedAsync(request, owner, [], default);
        });
        world.Sent.Messages.Should().BeEmpty("the day is covered");

        // His time off falls through: he covers again and the replacement is let go.
        await world.OnRequestAsync(own, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Cancelled;
            return service.EndedAsync(request, owner, default);
        });
        (await world.CoversAsync()).Should().Contain(c => c.Id == coverId && c.Status == LeaveTaskCoverStatuses.Accepted)
            .And.Contain(c => c.Id == replacement.Id && c.Status == LeaveTaskCoverStatuses.Closed);
    }

    [Fact]
    public async Task Approving_without_a_replacement_tells_the_owner_the_lead_and_whoever_decided()
    {
        var (world, _) = await CoveredByNimalAsync();
        var own = await world.AddRequestAsync(world.Nimal, To, To, LeaveRequestStatuses.Pending);
        (await world.ChooseAsync(own, new TaskCoverChoice(WithoutCoverReason: "Emergency"))).Should().BeNull();
        world.Sent.Messages.Clear();
        await world.OnRequestAsync(own, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Approved;
            return service.ApprovedAsync(request, owner, [world.Sara], default);
        });
        foreach (var person in new[] { world.Arjun, world.Lead, world.Sara })
            (await world.ToldAsync(person)).Single().Should().Contain("away too on 7 Jan");
    }

    [Fact]
    public async Task Cover_follows_changed_and_shortened_dates()
    {
        var (world, _) = await CoveredByNimalAsync();
        await world.OnRequestAsync(world.RequestId, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Cancelled;
            request.PartialCancelEffectiveDate = To;
            return service.ShortenedAsync(request, owner, default);
        });
        (await world.CoversAsync()).Single().ToDate.Should().Be(To.AddDays(-1));
        (await world.ToldAsync(world.Nimal)).Last().Should().Contain("back earlier").And.Contain("5–6 Jan");
    }

    private static TaskCoverChoice Replace(Guid coverId, Guid person) => new(Replacements: [new(coverId, person)]);

    /// <summary>Nimal covers Arjun 5 to 7, is away on the 5th (Sara takes over) and later asks for the 7th too.</summary>
    private static async Task<(World World, Guid CoverId, Guid First, Guid Second)> ReplacedOnTheFirstDayAsync()
    {
        var (world, coverId) = await CoveredByNimalAsync();
        var first = await world.AddRequestAsync(world.Nimal, From, From, LeaveRequestStatuses.Pending);
        (await world.ChooseAsync(first, Replace(coverId, world.Sara))).Should().BeNull();
        var second = await world.AddRequestAsync(world.Nimal, To, To, LeaveRequestStatuses.Pending);
        return (world, coverId, first, second);
    }

    [Fact]
    public async Task A_replacement_for_one_day_does_not_count_for_another()
    {
        var (world, coverId, first, second) = await ReplacedOnTheFirstDayAsync();
        (await world.ChooseAsync(second, null)).Should().Be(TaskCoverMessages.ReplaceYourself, "Sara only takes the 5th");
        await world.OnRequestAsync(second, async (service, request, owner) =>
        {
            (await service.DescribeAsync(request, owner, default)).Single().Value.Should().Be("Team Arjun, 2 tasks on 7 Jan. No replacement");
            world.Sent.Messages.Clear();
            request.Status = LeaveRequestStatuses.Approved;
            await service.ApprovedAsync(request, owner, [], default);
        });
        (await world.ToldAsync(world.Arjun)).Single().Should().Contain("away too on 7 Jan");

        (await world.ChooseAsync(second, Replace(coverId, world.Lead))).Should().BeNull();
        await world.OnRequestAsync(second, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Cancelled;
            return service.EndedAsync(request, owner, default);
        });
        var replacements = (await world.CoversAsync()).Where(c => c.ReplacesCoverId == coverId).ToList();
        replacements.Single(c => c.CoverEmployeeId == world.Lead).Status.Should().Be(LeaveTaskCoverStatuses.Closed);
        replacements.Single(c => c.CoverEmployeeId == world.Sara).Status.Should().Be(LeaveTaskCoverStatuses.Pending, "the 5th is still needed");
        await world.OnRequestAsync(first, async (service, request, owner) =>
            (await service.DescribeAsync(request, owner, default)).Single().Value.Should().Contain("Replacement Team Sara: waiting for an answer"));
    }

    [Fact]
    public async Task Someone_away_on_other_days_can_still_take_over_one_day()
    {
        var (world, coverId) = await CoveredByNimalAsync();
        await world.AddRequestAsync(world.Sara, From, From, LeaveRequestStatuses.Approved);
        var own = await world.AddRequestAsync(world.Nimal, To, To.AddDays(2), LeaveRequestStatuses.Pending);
        await world.AddRequestAsync(world.Sara, To.AddDays(2), To.AddDays(2), LeaveRequestStatuses.Approved);
        (await world.ChooseAsync(own, Replace(coverId, world.Sara))).Should().BeNull();
        var asked = (await world.CoversAsync()).Single(c => c.ReplacesCoverId == coverId);
        (await world.AnswerAsync(asked.Id, world.Sara, accept: true)).Should().BeNull();
    }

    [Fact]
    public async Task Someone_away_on_the_day_itself_cannot_take_over()
    {
        var (world, coverId) = await CoveredByNimalAsync();
        await world.AddRequestAsync(world.Sara, To, To, LeaveRequestStatuses.Approved);
        var own = await world.AddRequestAsync(world.Nimal, From, To, LeaveRequestStatuses.Pending);
        (await world.ChooseAsync(own, Replace(coverId, world.Sara))).Should().Be(TaskCoverMessages.Away);
    }

    [Fact]
    public async Task When_the_cover_person_is_back_early_their_replacement_stops_early()
    {
        var (world, coverId) = await CoveredByNimalAsync();
        var own = await world.AddRequestAsync(world.Nimal, From, To, LeaveRequestStatuses.Approved);
        (await world.ChooseAsync(own, Replace(coverId, world.Sara))).Should().BeNull();
        await world.OnRequestAsync(own, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Cancelled;
            request.PartialCancelEffectiveDate = To;
            return service.ShortenedAsync(request, owner, default);
        });
        var covers = await world.CoversAsync();
        covers.Single(c => c.ReplacesCoverId == coverId).ToDate.Should().Be(To.AddDays(-1));
        covers.Single(c => c.Id == coverId).ToDate.Should().Be(To, "the cover itself did not change");
        (await world.ToldAsync(world.Sara)).Last().Should().Contain("You only cover 5–6 Jan");
    }

    [Fact]
    public async Task Time_off_cut_short_still_has_cover_until_the_owner_is_back()
    {
        var world = await CreateAsync();
        await world.ChooseAsync(world.RequestId, Pick(world.Nimal, world.Task1, world.Task2));
        await world.OnRequestAsync(world.RequestId, (service, request, owner) =>
        {
            request.Status = LeaveRequestStatuses.Cancelled;
            request.PartialCancelEffectiveDate = To;
            return service.ShortenedAsync(request, owner, default);
        });
        var coverId = (await world.CoversAsync()).Single().Id;
        (await world.AnswerAsync(coverId, world.Nimal, accept: true)).Should().BeNull();
        var own = await world.AddRequestAsync(world.Nimal, From, From, LeaveRequestStatuses.Pending);
        (await world.ChooseAsync(own, null)).Should().Be(TaskCoverMessages.ReplaceYourself);
    }

    [Fact]
    public async Task Days_that_are_over_need_no_cover()
    {
        var (world, _) = await CoveredByNimalAsync();
        var own = await world.AddRequestAsync(world.Nimal, From, From, LeaveRequestStatuses.Pending);
        var late = await world.AddRequestAsync(world.Sara, From, From.AddDays(1), LeaveRequestStatuses.Pending); // her task is due on the 5th
        (await world.ChooseAsync(late, null)).Should().Be(TaskCoverMessages.PickSomeone);
        world.Clock.UtcNow = new DateTimeOffset(2027, 1, 6, 9, 0, 0, TimeSpan.Zero);
        (await world.ChooseAsync(own, null)).Should().BeNull();
        (await world.ChooseAsync(late, null)).Should().BeNull("only tasks due from today on count");
    }
}
