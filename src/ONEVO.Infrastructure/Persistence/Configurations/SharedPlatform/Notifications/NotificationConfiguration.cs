using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.SharedPlatform.Notifications;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("notifications");
        // Task 40a: clustered on (tenant_id, created_at, id) instead of the random GUID id, so new notifications
        // append at the end of the table. The primary key on id stays, nonclustered.
        builder.HasKey(n => n.Id).IsClustered(false);
        builder.HasIndex(n => new { n.TenantId, n.CreatedAt, n.Id })
            .IsClustered()
            .HasDatabaseName("cx_notifications_tenant_created");
        builder.Property(n => n.TemplateCode).HasMaxLength(100).IsRequired();
        builder.Property(n => n.Title).HasMaxLength(255).IsRequired();
        builder.Property(n => n.RelatedEntityType).HasMaxLength(40);

        builder.HasIndex(n => new { n.TenantId, n.RecipientUserId, n.IsRead, n.CreatedAt })
            .HasDatabaseName("ix_notifications_tenant_id_recipient_user_id_is_read_created_at");
    }
}
