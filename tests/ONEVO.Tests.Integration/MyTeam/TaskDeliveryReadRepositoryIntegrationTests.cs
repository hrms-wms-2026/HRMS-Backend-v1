using FluentAssertions;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Infrastructure.Persistence.Repositories.WorkManagement.Tasks;
using Xunit;

namespace ONEVO.Tests.Integration.MyTeam;

/// <summary>Runs the Task delivery report's assigned-task read on SQL Server, so its LINQ is known to translate.</summary>
public sealed class TaskDeliveryReadRepositoryIntegrationTests
{
    [Fact]
    public async Task Reads_open_tasks_and_tasks_completed_in_the_window_for_the_given_people()
    {
        var helper = await MyTeamDb.CreateAsync();
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 12, 10, 23, 59, 59, TimeSpan.Zero);

        Guid ann, bob;
        WorkTask open, doneInRange, doneByProgress, doneEarlier, checklist, deleted, bobs;
        string projectName;
        await using (var db = helper.NewContext())
        {
            ann = helper.AddEmployee(db).Id;
            bob = helper.AddEmployee(db).Id;
            var (projectId, rootId) = helper.AddProject(db, ann);
            projectName = db.Projects.Local.Single(p => p.Id == projectId).Name;
            var doing = helper.AddStatus(db, projectId, marksComplete: false);
            var done = helper.AddStatus(db, projectId, marksComplete: true);

            open = helper.AddTask(db, projectId, rootId, doing, 40, new DateOnly(2026, 12, 5), assigneeEmployeeId: ann);
            open.StoryPoints = 5;
            doneInRange = helper.AddTask(db, projectId, rootId, done, 100, new DateOnly(2026, 12, 3), assigneeEmployeeId: ann);
            doneInRange.CompletedAt = from.AddDays(3);
            doneByProgress = helper.AddTask(db, projectId, rootId, doing, 100, null, assigneeEmployeeId: ann);
            doneByProgress.CompletedAt = from.AddDays(1);
            doneEarlier = helper.AddTask(db, projectId, rootId, done, 100, null, assigneeEmployeeId: ann);
            doneEarlier.CompletedAt = from.AddDays(-5);
            checklist = helper.AddTask(db, projectId, rootId, doing, 0, null, assigneeEmployeeId: ann);
            checklist.TaskKind = WorkTaskKinds.EmployeeChecklist;
            deleted = helper.AddTask(db, projectId, rootId, doing, 0, null, assigneeEmployeeId: ann);
            deleted.IsDeleted = true;
            deleted.DeletedAt = from;
            bobs = helper.AddTask(db, projectId, rootId, doing, 0, null, assigneeEmployeeId: bob);
            await db.SaveChangesAsync();
        }

        await using var read = helper.NewContext();
        var repo = new EfTaskDeliveryReadRepository(read);

        var items = await repo.ListAssignedTasksAsync(helper.TenantId, [ann], from, to);

        items.Select(i => i.TaskId).Should().BeEquivalentTo([open.Id, doneInRange.Id, doneByProgress.Id]);
        var o = items.Single(i => i.TaskId == open.Id);
        o.IsComplete.Should().BeFalse();
        o.AssigneeId.Should().Be(ann);
        o.Project.Should().Be(projectName);
        o.DueDate.Should().Be(new DateOnly(2026, 12, 5));
        o.StoryPoints.Should().Be(5);
        var d = items.Single(i => i.TaskId == doneInRange.Id);
        d.IsComplete.Should().BeTrue();
        d.CompletedAt.Should().Be(from.AddDays(3));
        items.Single(i => i.TaskId == doneByProgress.Id).IsComplete.Should().BeTrue();

        (await repo.ListAssignedTasksAsync(helper.TenantId, [], from, to)).Should().BeEmpty();
        (await repo.ListAssignedTasksAsync(helper.TenantId, [bob], from, to)).Select(i => i.TaskId).Should().Equal(bobs.Id);
    }
}
