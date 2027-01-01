using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingActionConfiguration : IEntityTypeConfiguration<BulkOnboardingAction>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingAction> builder)
    {
        builder.ToTable("bulk_onboarding_actions");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.ActionType).HasMaxLength(30).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(30).IsRequired();
        builder.Property(x => x.ResultCode).HasMaxLength(60);
        builder.Property(x => x.Message).HasMaxLength(1000);

        builder.HasIndex(x => new { x.JobId, x.Sequence }).IsUnique();
        builder.HasIndex(x => new { x.BatchId, x.RecordId });

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingJob>()
            .WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingBatchRow>()
            .WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingOrgProposal>()
            .WithMany().HasForeignKey(x => x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
