using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingRevisionConfiguration : IEntityTypeConfiguration<BulkOnboardingRevision>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingRevision> builder)
    {
        builder.ToTable("bulk_onboarding_revisions");
        builder.HasKey(x => x.Id);

        builder.Property<ulong>("xmin").HasColumnName("xmin").IsRowVersion();
        builder.Property(x => x.UploadMode).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Status).HasMaxLength(20).IsRequired();
        builder.Property(x => x.FileName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.FileFormat).HasMaxLength(10).IsRequired();
        builder.Property(x => x.ChecksumSha256).HasMaxLength(64);
        builder.Property(x => x.SheetName).HasMaxLength(100);
        builder.Property(x => x.SheetNamesJson).IsJsonColumn().IsRequired();
        builder.Property(x => x.ColumnsJson).IsJsonColumn().IsRequired();
        builder.Property(x => x.MappingJson).IsJsonColumn();
        builder.Property(x => x.OptionsJson).IsJsonColumn();

        builder.HasIndex(x => new { x.BatchId, x.RevisionNumber }).IsUnique();

        builder.HasOne<BulkOnboardingBatch>()
            .WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ONEVO.Domain.Features.Storage.File.Entities.FileRecord>()
            .WithMany().HasForeignKey(x => x.FileRecordId).OnDelete(DeleteBehavior.Restrict);
    }
}
