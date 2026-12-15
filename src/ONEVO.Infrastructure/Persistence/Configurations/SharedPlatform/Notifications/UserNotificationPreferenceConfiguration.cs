using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.SharedPlatform.Notifications;

public sealed class UserNotificationPreferenceConfiguration : IEntityTypeConfiguration<UserNotificationPreference>
{
    public void Configure(EntityTypeBuilder<UserNotificationPreference> builder)
    {
        builder.ToTable("user_notification_preferences");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.SoundKey).HasMaxLength(20).IsRequired();
        builder.HasIndex(p => new { p.TenantId, p.UserId }).IsUnique()
            .HasDatabaseName("ux_user_notification_preferences_tenant_id_user_id");
    }
}
