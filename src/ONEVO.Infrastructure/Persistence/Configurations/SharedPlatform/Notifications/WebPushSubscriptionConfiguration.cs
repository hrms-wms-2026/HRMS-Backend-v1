using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.SharedPlatform.Notifications;

public sealed class WebPushSubscriptionConfiguration : IEntityTypeConfiguration<WebPushSubscription>
{
    public void Configure(EntityTypeBuilder<WebPushSubscription> builder)
    {
        builder.ToTable("web_push_subscriptions");
        builder.HasKey(s => s.Id);
        // Not unicode: a URL is ASCII, and the unique index key must stay under SQL Server's 1,700 bytes.
        builder.Property(s => s.Endpoint).HasMaxLength(WebPushSubscription.MaxEndpointLength).IsUnicode(false).IsRequired();
        builder.Property(s => s.P256dh).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(s => s.Auth).HasMaxLength(50).IsUnicode(false).IsRequired();
        builder.HasIndex(s => new { s.TenantId, s.Endpoint }).IsUnique()
            .HasDatabaseName("ux_web_push_subscriptions_tenant_id_endpoint");
        builder.HasIndex(s => new { s.TenantId, s.UserId })
            .HasDatabaseName("ix_web_push_subscriptions_tenant_id_user_id");
    }
}
