using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Domain.Features.WorkManagement.Tasks.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.Leave;

public class LeaveTaskCoverConfiguration : IEntityTypeConfiguration<LeaveTaskCover>
{
    public void Configure(EntityTypeBuilder<LeaveTaskCover> builder)
    {
        builder.ToTable("leave_task_covers");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Status).HasMaxLength(20).IsRequired();
        builder.Property(c => c.DeclineReason).HasMaxLength(LeaveTaskCover.MaxDeclineReasonLength);

        builder.HasIndex(c => new { c.TenantId, c.LeaveRequestId }).HasDatabaseName("ix_leave_task_covers_tenant_request");
        // "What am I covering today?" runs on every task a cover person opens.
        builder.HasIndex(c => new { c.TenantId, c.CoverEmployeeId, c.Status, c.ToDate })
            .HasDatabaseName("ix_leave_task_covers_tenant_person_status");

        builder.HasOne<LeaveRequest>().WithMany().HasForeignKey(c => c.LeaveRequestId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Employee>().WithMany().HasForeignKey(c => c.CoverEmployeeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LeaveTaskCover>().WithMany().HasForeignKey(c => c.ReplacesCoverId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class LeaveTaskCoverTaskConfiguration : IEntityTypeConfiguration<LeaveTaskCoverTask>
{
    public void Configure(EntityTypeBuilder<LeaveTaskCoverTask> builder)
    {
        builder.ToTable("leave_task_cover_tasks");
        builder.HasKey(t => t.Id);
        builder.HasIndex(t => new { t.TenantId, t.LeaveTaskCoverId, t.TaskId })
            .IsUnique()
            .HasDatabaseName("ux_leave_task_cover_tasks_cover_task");

        builder.HasOne<LeaveTaskCover>().WithMany().HasForeignKey(t => t.LeaveTaskCoverId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<WorkTask>().WithMany().HasForeignKey(t => t.TaskId).OnDelete(DeleteBehavior.Cascade);
    }
}
