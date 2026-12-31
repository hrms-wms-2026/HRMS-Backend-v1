using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.WorkManagement;

public class TaskClockingSessionConfiguration : IEntityTypeConfiguration<TaskClockingSession>
{
    public void Configure(EntityTypeBuilder<TaskClockingSession> builder)
    {
        builder.ToTable("task_clocking_sessions");
        // Task 40a: clustered on (tenant_id, clock_in_at, id) instead of the random GUID id, so new sessions append at
        // the end of the table. The primary key on id stays, nonclustered.
        builder.HasKey(session => session.Id).IsClustered(false);
        builder.HasIndex(session => new { session.TenantId, session.ClockInAt, session.Id })
            .IsClustered()
            .HasDatabaseName("cx_task_clocking_sessions_tenant_clock_in");
        builder.Property(session => session.Reason);

        builder.HasIndex(session => new { session.TenantId, session.TaskId })
            .HasDatabaseName("ix_task_clocking_sessions_one_open_per_task")
            .IsUnique()
            .HasFilter("clock_out_at IS NULL");

        builder.HasIndex(session => new { session.TenantId, session.TaskId, session.ClockInAt })
            .HasDatabaseName("ix_task_clocking_sessions_tenant_id_task_id_clock_in_at");

        // One employee's sessions in a time range: the day planner and the weekly work progress widget.
        builder.HasIndex(session => new { session.TenantId, session.EmployeeId, session.ClockInAt })
            .HasDatabaseName("ix_task_clocking_sessions_tenant_id_employee_id_clock_in_at");

        builder.HasOne<WorkTask>().WithMany().HasForeignKey(session => session.TaskId).OnDelete(DeleteBehavior.Restrict);
    }
}
