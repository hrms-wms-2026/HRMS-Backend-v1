using FluentAssertions;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories.CoreHr;
using Xunit;

namespace ONEVO.Tests.Integration.MyTeam;

/// <summary>Runs the Onboarding &amp; offboarding progress report's checklist read on SQL Server, so its LINQ is known to
/// translate, and checks each task's effective state matches the Overview card's rule.</summary>
public sealed class ChecklistProgressReadRepositoryIntegrationTests
{
    [Fact]
    public async Task Reads_effective_checklist_state_for_the_legal_entity_and_skips_cancelled_offboarding()
    {
        var helper = await MyTeamDb.CreateAsync();
        var due = new DateOnly(2026, 12, 10);

        Guid ann, ben, record;
        string? department;
        await using (var db = helper.NewContext())
        {
            var departmentId = helper.AddDepartment(db);
            department = db.Departments.Local.Single(d => d.Id == departmentId).Name;
            var annEmployee = helper.AddEmployee(db, departmentId);
            ann = annEmployee.Id;
            ben = helper.AddEmployee(db).Id;

            var otherEntity = new LegalEntity
            {
                Id = Guid.NewGuid(), TenantId = helper.TenantId, Name = "Other Co",
                Timezone = "UTC", WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(17, 0),
                StandardWorkingDays = "[1,2,3,4,5]", BreakDurationMinutes = 60,
            };
            db.LegalEntities.Add(otherEntity);
            var elsewhere = helper.AddEmployee(db, legalEntityId: otherEntity.Id).Id;

            var (projectId, rootId) = helper.AddProject(db, ann);
            var doing = helper.AddStatus(db, projectId, marksComplete: false);
            var done = helper.AddStatus(db, projectId, marksComplete: true);
            var finishedWork = helper.AddTask(db, projectId, rootId, done, 100, due);
            var fullProgress = helper.AddTask(db, projectId, rootId, doing, 100, due);
            var openWork = helper.AddTask(db, projectId, rootId, doing, 20, due);

            record = Guid.NewGuid();
            var cancelled = Guid.NewGuid();
            db.OffboardingRecords.Add(new OffboardingRecord
            {
                Id = record, TenantId = helper.TenantId, EmployeeId = ben, Reason = "resignation",
                LastWorkingDate = new DateOnly(2026, 12, 31), KnowledgeRiskLevel = "low",
                Status = OffboardingRecordStatuses.InProgress, InitiatedById = MyTeamDb.UserIdOf(db, ann),
                CreatedAt = new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero),
            });
            db.OffboardingRecords.Add(new OffboardingRecord
            {
                Id = cancelled, TenantId = helper.TenantId, EmployeeId = ben, Reason = "resignation",
                LastWorkingDate = new DateOnly(2026, 11, 30), KnowledgeRiskLevel = "low",
                Status = OffboardingRecordStatuses.Cancelled, InitiatedById = MyTeamDb.UserIdOf(db, ann),
            });

            void Checklist(Guid employee, string title, string lifecycle = "onboarding", string status = "pending",
                Guid? workTask = null, Guid? offboarding = null) =>
                db.EmployeeChecklistTasks.Add(new EmployeeChecklistTask
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, EmployeeId = employee, LifecycleType = lifecycle,
                    TaskTitle = title, OwnerType = "hr", AssignedToId = MyTeamDb.UserIdOf(db, ann), DueDate = due,
                    Status = status, WorkTaskId = workTask, OffboardingRecordId = offboarding,
                });

            Checklist(ann, "Plain done", status: EmployeeChecklistTaskStatuses.Completed);
            Checklist(ann, "Plain open");
            Checklist(ann, "Bypassed", status: EmployeeChecklistTaskStatuses.Bypassed);
            Checklist(ann, "Work done", workTask: finishedWork.Id);              // checklist row still pending
            Checklist(ann, "Work at 100", workTask: fullProgress.Id);
            Checklist(ann, "Work open", status: EmployeeChecklistTaskStatuses.Completed, workTask: openWork.Id);
            Checklist(ben, "Return laptop", "offboarding", offboarding: record);
            Checklist(ben, "Cancelled item", "offboarding", offboarding: cancelled);
            Checklist(elsewhere, "Other company");
            await db.SaveChangesAsync();
        }

        await using var read = helper.NewContext();
        var tasks = await new EfChecklistProgressReadRepository(read).ListAsync(helper.TenantId, helper.LegalEntityId);

        tasks.Select(t => t.Title).Should().BeEquivalentTo(
            "Plain done", "Plain open", "Bypassed", "Work done", "Work at 100", "Work open", "Return laptop");
        var state = tasks.ToDictionary(t => t.Title, t => (t.IsCompleted, t.IsBypassed));
        state["Plain done"].Should().Be((true, false));
        state["Plain open"].Should().Be((false, false));
        state["Bypassed"].Should().Be((false, true));
        state["Work done"].Should().Be((true, false));
        state["Work at 100"].Should().Be((true, false));
        state["Work open"].Should().Be((false, false));

        var plain = tasks.Single(t => t.Title == "Plain open");
        plain.EmployeeId.Should().Be(ann);
        plain.Department.Should().Be(department);
        plain.LifecycleType.Should().Be("onboarding");
        plain.DueDate.Should().Be(due);
        plain.OffboardingRecordId.Should().BeNull();

        var off = tasks.Single(t => t.Title == "Return laptop");
        off.OffboardingRecordId.Should().Be(record);
        off.OffboardingStartedAt.Should().Be(new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero));
        off.LastWorkingDate.Should().Be(new DateOnly(2026, 12, 31));
    }
}
