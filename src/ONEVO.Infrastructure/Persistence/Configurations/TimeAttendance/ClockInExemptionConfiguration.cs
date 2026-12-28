using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.TimeAttendance;

public sealed class ClockInExemptionConfiguration : IEntityTypeConfiguration<ClockInExemption>
{
    public void Configure(EntityTypeBuilder<ClockInExemption> builder)
    {
        builder.ToTable("clock_in_exemptions");
        builder.HasKey(x => x.Id);

        builder.HasIndex(x => new { x.TenantId, x.EmployeeId, x.StartsOn })
            .IsUnique()
            .HasDatabaseName("ux_clock_in_exemptions_tenant_employee_starts_on");

        builder.HasOne<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ONEVO.Domain.Features.InfrastructureModule.Entities.User>()
            .WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(DeleteBehavior.NoAction);
    }
}
