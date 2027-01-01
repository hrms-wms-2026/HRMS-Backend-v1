using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingEventConfiguration : IEntityTypeConfiguration<BulkOnboardingEvent>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingEvent> builder)
    {
        builder.ToTable("bulk_onboarding_events");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.EventType).HasMaxLength(40).IsRequired();
        builder.Property(x => x.Summary).HasMaxLength(500).IsRequired();

        builder.HasIndex(x => new { x.BatchId, x.CreatedAt });

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingBatchRow>()
            .WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
    }
}
