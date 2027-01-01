using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingJobConfiguration : IEntityTypeConfiguration<BulkOnboardingJob>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingJob> builder)
    {
        builder.ToTable("bulk_onboarding_jobs");
        builder.HasKey(x => x.Id);

        builder.Property<ulong>("xmin").HasColumnName("xmin").IsRowVersion();
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();

        // A plan is confirmed once, and a run never has two unfinished jobs, however many times Confirm is pressed.
        builder.HasIndex(x => x.PlanId).IsUnique();
        builder.HasIndex(x => x.BatchId).IsUnique().HasFilter("status IN ('queued', 'processing')")
            .HasDatabaseName("ux_bulk_onboarding_jobs_one_active_per_batch");
        builder.HasIndex(x => new { x.Status, x.CreatedAt });

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingPlan>()
            .WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
    }
}
