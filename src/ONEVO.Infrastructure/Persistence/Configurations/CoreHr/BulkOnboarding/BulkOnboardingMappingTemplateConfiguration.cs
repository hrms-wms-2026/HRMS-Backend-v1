using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Infrastructure.Persistence.SqlServer;

namespace ONEVO.Infrastructure.Persistence.Configurations.CoreHr.BulkOnboarding;

public class BulkOnboardingMappingTemplateConfiguration : IEntityTypeConfiguration<BulkOnboardingMappingTemplate>
{
    public void Configure(EntityTypeBuilder<BulkOnboardingMappingTemplate> builder)
    {
        builder.ToTable("bulk_onboarding_mapping_templates");
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Name).HasMaxLength(100).IsRequired();
        builder.Property(x => x.MappingJson).IsJsonColumn().IsRequired();
        builder.Property(x => x.OptionsJson).IsJsonColumn();

        builder.HasIndex(x => new { x.TenantId, x.LegalEntityId, x.Name }).IsUnique().HasFilter("is_deleted = 0");

        builder.HasOne<ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity>()
            .WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.Restrict);
    }
}
