using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Infrastructure.Persistence.Configurations.TimeAttendance;

public sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> b)
    {
        b.ToTable("attendance_records");
        b.Property(x => x.WorkTimeType).HasMaxLength(20);
        b.Property(x => x.ScheduleTimezone).HasMaxLength(50); b.Property(x => x.HolidayName).HasMaxLength(100);
        b.Property(x => x.AttendanceSource).HasMaxLength(20); b.Property(x => x.Status).HasMaxLength(30).IsRequired();
        // Task 40a: clustered on the unique (tenant_id, employee_id, date) instead of the random GUID id, so one
        // person's days sit together and a team's date range reads them without a lookup per row. The primary key
        // on id stays, nonclustered.
        b.HasKey(x => x.Id).IsClustered(false);
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.Date }).IsUnique().IsClustered();
        b.HasIndex(x => new { x.TenantId, x.Date });
    }
}

public sealed class PresenceSessionConfiguration : IEntityTypeConfiguration<PresenceSession>
{
    public void Configure(EntityTypeBuilder<PresenceSession> b)
    {
        b.ToTable("presence_sessions");
        b.Property(x => x.Source).HasMaxLength(20); b.Property(x => x.Status).HasMaxLength(20);
        // Task 40a: clustered on the unique (tenant_id, employee_id, date), as attendance_records.
        b.HasKey(x => x.Id).IsClustered(false);
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.Date }).IsUnique().IsClustered();
    }
}

public sealed class BreakRecordConfiguration : IEntityTypeConfiguration<BreakRecord>
{
    public void Configure(EntityTypeBuilder<BreakRecord> b)
    {
        b.ToTable("break_records");
        // Task 40a: clustered on (tenant_id, break_start, id) instead of the random GUID id, so new breaks append at
        // the end of the table. The primary key on id stays, nonclustered.
        b.HasKey(x => x.Id).IsClustered(false);
        b.HasIndex(x => new { x.TenantId, x.BreakStart, x.Id })
            .IsClustered()
            .HasDatabaseName("cx_break_records_tenant_break_start");
        b.Property(x => x.BreakType).HasMaxLength(30);
        b.Property<ulong>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();
        b.HasIndex(x => new { x.TenantId, x.EmployeeId, x.BreakStart });
        b.HasIndex(x => new { x.TenantId, x.EmployeeId })
            .IsUnique()
            .HasFilter("break_end IS NULL")
            .HasDatabaseName("ux_break_records_one_open_per_employee");
    }
}
