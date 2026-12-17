using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.SharedPlatform.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.SharedPlatform.Outbox;

public class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");

        // Task 40a: clustered on (tenant_id, created_at, id) instead of the random GUID id, so new messages append at
        // the end of each tenant's range. tenant_id is null for platform messages; a nonunique clustered index allows
        // that. The primary key on id stays, nonclustered.
        builder.HasKey(m => m.Id).IsClustered(false);
        builder.HasIndex(m => new { m.TenantId, m.CreatedAt, m.Id })
            .IsClustered()
            .HasDatabaseName("cx_outbox_messages_tenant_created");

        builder.Property(m => m.Type).HasMaxLength(150).IsRequired();
        builder.Property(m => m.EncryptedPayload).IsRequired();
        builder.Property(m => m.Status).HasMaxLength(20).IsRequired();
        builder.Property(m => m.LastError).HasMaxLength(2000);
        builder.Property(m => m.DeduplicationKey).HasMaxLength(200);
        builder.HasIndex(m => m.DeduplicationKey)
            .IsUnique()
            .HasFilter("deduplication_key IS NOT NULL")
            .HasDatabaseName("ix_outbox_messages_deduplication_key");
        builder.Property(m => m.LockedBy).HasMaxLength(OutboxMessage.LockedByMaxLength);

        // Claim, due branch: WHERE status = 'pending' AND next_attempt_at <= now() ORDER BY next_attempt_at
        builder.HasIndex(m => new { m.Status, m.NextAttemptAt });

        // Claim, recovery branch: WHERE status = 'processing' AND locked_until < now() (expired leases)
        builder.HasIndex(m => m.LockedUntil)
            .HasFilter("status = 'processing'")
            .HasDatabaseName("ix_outbox_messages_processing_locked_until");
    }
}
