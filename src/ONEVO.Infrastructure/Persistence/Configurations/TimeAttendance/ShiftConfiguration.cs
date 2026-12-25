using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.TimeAttendance;

public sealed class ShiftConfiguration : IEntityTypeConfiguration<Shift>
{
    public void Configure(EntityTypeBuilder<Shift> builder)
    {
        builder.ToTable("shifts");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(60).IsRequired();
        builder.Property(x => x.Colour).HasMaxLength(20).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.LegalEntityId, x.Name })
            .IsUnique()
            .HasDatabaseName("ux_shifts_tenant_legal_entity_name");

        builder.HasOne<ONEVO.Domain.Features.OrgStructure.Entities.LegalEntity>()
            .WithMany().HasForeignKey(x => x.LegalEntityId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ONEVO.Domain.Features.InfrastructureModule.Entities.User>()
            .WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ShiftTimeConfiguration : IEntityTypeConfiguration<ShiftTime>
{
    public void Configure(EntityTypeBuilder<ShiftTime> builder)
    {
        builder.ToTable("shift_times", t => t.HasCheckConstraint("ck_shift_times_end_after_start", "end_time > start_time"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Start).HasColumnName("start_time");
        builder.Property(x => x.End).HasColumnName("end_time");

        builder.HasIndex(x => new { x.TenantId, x.ShiftId, x.EffectiveFrom })
            .IsUnique()
            .HasDatabaseName("ux_shift_times_tenant_shift_effective_from");

        builder.HasOne<Shift>()
            .WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ONEVO.Domain.Features.InfrastructureModule.Entities.User>()
            .WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class EmployeeShiftOverrideConfiguration : IEntityTypeConfiguration<EmployeeShiftOverride>
{
    public void Configure(EntityTypeBuilder<EmployeeShiftOverride> builder)
    {
        builder.ToTable("employee_shift_overrides", t =>
        {
            t.HasCheckConstraint("ck_employee_shift_overrides_kind", "kind IN ('temporary', 'day')");
            t.HasCheckConstraint("ck_employee_shift_overrides_dates", "ends_on >= starts_on");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        builder.Property(x => x.WorkingDays).HasMaxLength(32).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.EmployeeId, x.StartsOn })
            .HasDatabaseName("ix_employee_shift_overrides_tenant_employee_starts_on");

        builder.HasIndex(x => new { x.EmployeeId, x.StartsOn })
            .IsUnique()
            .HasFilter("kind = 'day'")
            .HasDatabaseName("ux_employee_shift_overrides_employee_day");

        builder.HasOne<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<Shift>()
            .WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ONEVO.Domain.Features.InfrastructureModule.Entities.User>()
            .WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}

public sealed class ShiftAssignmentChangeConfiguration : IEntityTypeConfiguration<ShiftAssignmentChange>
{
    public void Configure(EntityTypeBuilder<ShiftAssignmentChange> builder)
    {
        builder.ToTable("shift_assignment_changes", t => t.HasCheckConstraint(
            "ck_shift_assignment_changes_kind", "kind IN ('regular', 'temporary', 'day', 'times')"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasMaxLength(20).IsRequired();
        builder.Property(x => x.Before).HasColumnName("before_text").HasMaxLength(200).IsRequired();
        builder.Property(x => x.After).HasColumnName("after_text").HasMaxLength(200).IsRequired();
        builder.Property(x => x.Details).HasMaxLength(300);

        builder.HasIndex(x => new { x.TenantId, x.EmployeeId, x.ChangedAt })
            .HasDatabaseName("ix_shift_assignment_changes_tenant_employee_changed_at");

        builder.HasOne<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ONEVO.Domain.Features.InfrastructureModule.Entities.User>()
            .WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
