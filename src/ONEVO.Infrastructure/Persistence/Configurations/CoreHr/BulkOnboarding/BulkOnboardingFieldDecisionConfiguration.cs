using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingFieldDecisionConfiguration : IEntityTypeConfiguration<BulkOnboardingFieldDecision>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingFieldDecision> builder)
    {
        builder.ToTable("bulk_onboarding_field_decisions");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.FieldKey).HasMaxLength(60).IsRequired();
        builder.Property(x => x.CurrentValueHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ProposedValueHash).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ValueSource).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Choice).HasMaxLength(20).IsRequired();

        // One live decision per field; earlier ones stay behind it as history.
        builder.HasIndex(x => new { x.RecordId, x.FieldKey }).IsUnique().HasFilter("superseded_at IS NULL");
        builder.HasIndex(x => x.BatchId);

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingBatchRow>()
            .WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
    }
}
