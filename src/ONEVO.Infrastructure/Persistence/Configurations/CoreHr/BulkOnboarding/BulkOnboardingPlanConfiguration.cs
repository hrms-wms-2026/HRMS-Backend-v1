using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingPlanConfiguration : IEntityTypeConfiguration<BulkOnboardingPlan>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingPlan> builder)
    {
        builder.ToTable("bulk_onboarding_plans");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.CreateRecordIdsJson).IsJsonColumn().IsRequired();
        builder.Property(x => x.UpdateRecordIdsJson).IsJsonColumn().IsRequired();
        builder.Property(x => x.ProposalIdsJson).IsJsonColumn().IsRequired();

        builder.HasIndex(x => x.BatchId);

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}
