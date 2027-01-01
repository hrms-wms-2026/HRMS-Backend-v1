using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingRevisionRowConfiguration : IEntityTypeConfiguration<BulkOnboardingRevisionRow>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingRevisionRow> builder)
    {
        builder.ToTable("bulk_onboarding_revision_rows");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Classification).HasMaxLength(20).IsRequired();
        builder.Property(x => x.CellsEncrypted).IsRequired();
        builder.Property(x => x.IssuesJson).IsJsonColumn().IsRequired();

        builder.HasIndex(x => new { x.RevisionId, x.RowNumber }).IsUnique();
        builder.HasIndex(x => x.RecordId);

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingRevision>()
            .WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<BulkOnboardingBatchRow>()
            .WithMany().HasForeignKey(x => x.RecordId).OnDelete(DeleteBehavior.Restrict);
    }
}
