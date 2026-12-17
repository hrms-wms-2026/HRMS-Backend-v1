using FluentAssertions;
using ONEVO.Application.Features.WorkManagement.Sprints.Services;
using ONEVO.Domain.Features.WorkManagement.Sprints.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Infrastructure.Persistence.Repositories.WorkManagement;
using Xunit;

namespace ONEVO.Tests.Integration.MyTeam;

/// <summary>Runs the Milestone progress report's read on SQL Server, so its LINQ translates, and checks the membership,
/// date-overlap, draft and task rules.</summary>
public sealed class MilestoneProgressReadRepositoryIntegrationTests
{
    private static readonly DateOnly From = new(2026, 12, 1), To = new(2026, 12, 31);

    [Fact]
    public async Task Reads_milestones_of_the_members_projects_with_tasks_and_logs()
    {
        var helper = await MyTeamDb.CreateAsync();
        Guid ann, inWindow, openEnded, draft;
        WorkTask done, byProgress, open;
        await using (var db = helper.NewContext())
        {
            ann = helper.AddEmployee(db).Id;
            var bob = helper.AddEmployee(db).Id;
            var (mine, root) = helper.AddProject(db, ann);
            var (theirs, theirRoot) = helper.AddProject(db, bob);
            var (closed, closedRoot) = helper.AddProject(db, ann, active: false);
            var doing = helper.AddStatus(db, mine, marksComplete: false);
            var finished = helper.AddStatus(db, mine, marksComplete: true);

            Sprint Add(Guid project, string name, string status, DateOnly? start, DateOnly? end, bool deleted = false)
            {
                var sprint = new Sprint
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, ProjectId = project, Name = name, Status = status,
                    StartDate = start, EndDate = end, IsDeleted = deleted, Goal = name == "In window" ? "Ship it" : null,
                };
                db.Sprints.Add(sprint);
                return sprint;
            }

            var a = Add(mine, "In window", SprintStatuses.Active, new DateOnly(2026, 11, 20), new DateOnly(2026, 12, 5));
            inWindow = a.Id;
            openEnded = Add(mine, "Open end", SprintStatuses.Active, new DateOnly(2026, 12, 31), null).Id;
            draft = Add(mine, "Draft", SprintStatuses.Draft, null, null).Id;
            Add(mine, "Before", SprintStatuses.Complete, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));
            Add(mine, "After", SprintStatuses.Active, new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 10));
            Add(mine, "Deleted", SprintStatuses.Active, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), deleted: true);
            Add(theirs, "Not a member", SprintStatuses.Active, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));
            Add(closed, "Inactive project", SprintStatuses.Active, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));

            done = helper.AddTask(db, mine, root, finished, 0, null);
            byProgress = helper.AddTask(db, mine, root, doing, 100, null);
            open = helper.AddTask(db, mine, root, doing, 10, new DateOnly(2026, 12, 3));
            var checklist = helper.AddTask(db, mine, root, doing, 0, null);
            checklist.TaskKind = WorkTaskKinds.EmployeeChecklist;
            var gone = helper.AddTask(db, mine, root, doing, 0, null);
            gone.IsDeleted = true;
            gone.DeletedAt = DateTimeOffset.UtcNow;
            foreach (var task in new[] { done, byProgress, open, checklist, gone })
                task.SprintId = inWindow;

            var created = SprintActivityLogFactory.Create(helper.TenantId, inWindow, ann, SprintActivityActions.Created);
            created.OccurredAt = new DateTimeOffset(2026, 11, 19, 9, 0, 0, TimeSpan.Zero);
            var started = SprintActivityLogFactory.Create(helper.TenantId, inWindow, ann, SprintActivityActions.Started);
            started.OccurredAt = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
            var added = SprintActivityLogFactory.Create(helper.TenantId, inWindow, ann, SprintActivityActions.TasksAdded,
                details: new { taskIds = new[] { open.Id } });
            added.OccurredAt = new DateTimeOffset(2026, 11, 25, 9, 0, 0, TimeSpan.Zero);
            var edited = SprintActivityLogFactory.Create(helper.TenantId, inWindow, ann, SprintActivityActions.Edited);
            db.SprintActivityLogs.AddRange(created, started, added, edited);
            await db.SaveChangesAsync();
        }

        await using var read = helper.NewContext();
        var items = await new EfMilestoneProgressReadRepository(read).ListForMemberAsync(helper.TenantId, ann, From, To);

        items.Select(i => i.SprintId).Should().BeEquivalentTo([inWindow, openEnded, draft]);
        var item = items.Single(i => i.SprintId == inWindow);
        item.Goal.Should().Be("Ship it");
        item.CreatedByEmployeeId.Should().Be(ann);
        item.StartedAt.Should().Be(new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero));
        item.Tasks.Select(t => (t.TaskId, t.Complete)).Should().BeEquivalentTo(
            [(done.Id, true), (byProgress.Id, true), (open.Id, false)]);
        item.Tasks.Single(t => t.TaskId == open.Id).DueDate.Should().Be(new DateOnly(2026, 12, 3));
        item.TasksAdded.Should().ContainSingle().Which.DetailsJson.Should().Contain(open.Id.ToString());
        items.Single(i => i.SprintId == draft).Tasks.Should().BeEmpty();
    }
}
