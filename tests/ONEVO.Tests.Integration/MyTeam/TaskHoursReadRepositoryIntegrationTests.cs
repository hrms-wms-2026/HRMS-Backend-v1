using FluentAssertions;
using ONEVO.Domain.Features.WorkManagement.Sprints.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;
using ONEVO.Infrastructure.Persistence.Repositories.WorkManagement.Tasks;
using Xunit;

namespace ONEVO.Tests.Integration.MyTeam;

/// <summary>Runs the Project hours report's task and session reads on SQL Server, so their LINQ is known to translate.</summary>
public sealed class TaskHoursReadRepositoryIntegrationTests
{
    [Fact]
    public async Task Reads_task_details_assignee_and_all_time_sessions()
    {
        var helper = await MyTeamDb.CreateAsync();
        var start = new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

        Guid ann, bob;
        WorkTask sprinted, plain, deleted;
        string projectName;
        await using (var db = helper.NewContext())
        {
            ann = helper.AddEmployee(db).Id;
            bob = helper.AddEmployee(db).Id;
            var (projectId, rootId) = helper.AddProject(db, ann);
            projectName = db.Projects.Local.Single(p => p.Id == projectId).Name;
            var doing = helper.AddStatus(db, projectId, marksComplete: false);
            var done = helper.AddStatus(db, projectId, marksComplete: true);

            var sprint = new Sprint { Id = Guid.NewGuid(), TenantId = helper.TenantId, ProjectId = projectId, Name = "Sprint 4" };
            db.Sprints.Add(sprint);

            sprinted = helper.AddTask(db, projectId, rootId, doing, 40, new DateOnly(2026, 11, 20), assigneeEmployeeId: ann,
                estimatedHours: 6m);
            sprinted.SprintId = sprint.Id;
            plain = helper.AddTask(db, projectId, rootId, done, 100, null);
            plain.CompletedAt = start.AddDays(1);
            deleted = helper.AddTask(db, projectId, rootId, doing, 0, null);
            deleted.IsDeleted = true;
            deleted.DeletedAt = start;

            void Session(WorkTask task, Guid who, DateTimeOffset clockIn, DateTimeOffset? clockOut, bool removed = false) =>
                db.TaskClockingSessions.Add(new TaskClockingSession
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, TaskId = task.Id, EmployeeId = who,
                    ClockInAt = clockIn, ClockOutAt = clockOut, IsDeleted = removed,
                    DurationMinutes = clockOut is null ? null : (int)(clockOut.Value - clockIn).TotalMinutes,
                });

            Session(sprinted, ann, start, start.AddHours(2));
            Session(sprinted, bob, start.AddDays(-40), start.AddDays(-40).AddHours(3)); // long ago, someone else
            Session(sprinted, ann, start.AddHours(5), null);                            // still open
            Session(sprinted, ann, start.AddHours(3), start.AddHours(4), removed: true);
            Session(plain, ann, start, start.AddHours(1));
            await db.SaveChangesAsync();
        }

        await using var read = helper.NewContext();
        var repo = new EfTaskHoursReadRepository(read);
        var ids = new[] { sprinted.Id, plain.Id, deleted.Id };

        var tasks = await repo.GetTasksAsync(helper.TenantId, ids);

        tasks.Keys.Should().BeEquivalentTo([sprinted.Id, plain.Id]);
        var s = tasks[sprinted.Id];
        s.ShortId.Should().Be(sprinted.ShortId);
        s.Project.Should().Be(projectName);
        s.Sprint.Should().Be("Sprint 4");
        s.Status.Should().Be("Doing");
        s.IsComplete.Should().BeFalse();
        s.DueDate.Should().Be(new DateOnly(2026, 11, 20));
        s.EstimatedHours.Should().Be(6m);
        s.AssigneeId.Should().Be(ann);
        var p = tasks[plain.Id];
        p.Sprint.Should().BeNull();
        p.Status.Should().Be("Done");
        p.IsComplete.Should().BeTrue();
        p.CompletedAt.Should().Be(start.AddDays(1));
        p.AssigneeId.Should().BeNull();

        var sessions = await repo.ListSessionsForTasksAsync(helper.TenantId, ids);
        sessions.Count(x => x.TaskId == sprinted.Id).Should().Be(3);
        sessions.Should().Contain(x => x.TaskId == sprinted.Id && x.ClockOut == null);
        sessions.Count(x => x.TaskId == plain.Id).Should().Be(1);

        (await repo.GetTasksAsync(Guid.NewGuid(), ids)).Should().BeEmpty();
        (await repo.ListSessionsForTasksAsync(Guid.NewGuid(), ids)).Should().BeEmpty();
    }
}
