using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.WorkManagement;

public class TaskAssignmentConfiguration : IEntityTypeConfiguration<TaskAssignment>
{
    public void Configure(EntityTypeBuilder<TaskAssignment> builder)
    {
        builder.ToTable("task_assignments");
        builder.HasKey(a => a.Id);
        // SEC-00 finding 2: tenant_id copied from the parent row, under RLS like every tenant table.
        builder.HasIndex(a => a.TenantId).HasDatabaseName("ix_task_assignments_tenant_id");

        builder.HasIndex(a => a.TaskId).IsUnique()
            .HasDatabaseName("ix_task_assignments_one_per_task");

        builder.HasOne<WorkTask>().WithMany().HasForeignKey(a => a.TaskId).OnDelete(DeleteBehavior.Cascade);
    }
}
