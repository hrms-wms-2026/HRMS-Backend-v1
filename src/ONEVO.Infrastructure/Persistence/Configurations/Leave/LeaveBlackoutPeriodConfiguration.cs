using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.Leave.Blackout.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.Leave;

public class LeaveBlackoutPeriodConfiguration : IEntityTypeConfiguration<LeaveBlackoutPeriod>
{
    public void Configure(EntityTypeBuilder<LeaveBlackoutPeriod> builder)
    {
        builder.ToTable("leave_blackout_periods", t =>
            t.HasCheckConstraint("ck_leave_blackout_periods_dates", "end_date >= start_date"));
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Name).HasMaxLength(LeaveBlackoutPeriod.NameMaxLength).IsRequired();
        builder.Property(b => b.Reason).HasMaxLength(LeaveBlackoutPeriod.ReasonMaxLength);
        // Primitive collections: JSON arrays in nvarchar(max). Scope is matched in memory after the date filter.
        builder.Property(b => b.LegalEntityIds);
        builder.Property(b => b.DepartmentIds);
        builder.Property(b => b.LeaveTypeIds);

        builder.HasIndex(b => new { b.TenantId, b.StartDate, b.EndDate })
            .HasDatabaseName("ix_leave_blackout_periods_tenant_id_start_date_end_date");
    }
}
