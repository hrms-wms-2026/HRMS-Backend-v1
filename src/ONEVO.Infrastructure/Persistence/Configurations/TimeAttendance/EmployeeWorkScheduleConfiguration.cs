using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.TimeAttendance;

public sealed class EmployeeWorkScheduleConfiguration : IEntityTypeConfiguration<EmployeeWorkSchedule>
{
    public void Configure(EntityTypeBuilder<EmployeeWorkSchedule> builder)
    {
        builder.ToTable("employee_work_schedules");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Start).HasColumnName("start_time");
        builder.Property(x => x.End).HasColumnName("end_time");
        builder.Property(x => x.WorkingDays).HasMaxLength(32).IsRequired();

        builder.HasIndex(x => new { x.TenantId, x.EmployeeId, x.EffectiveFrom })
            .IsUnique()
            .HasDatabaseName("ux_employee_work_schedules_tenant_employee_effective_from");

        builder.HasOne<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<Shift>()
            .WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ONEVO.Domain.Features.InfrastructureModule.Entities.User>()
            .WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
