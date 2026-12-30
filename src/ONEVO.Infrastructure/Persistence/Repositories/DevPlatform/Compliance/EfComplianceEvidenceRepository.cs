using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;
using ONEVO.Application.Features.DevPlatform.Compliance.RepositoryInterfaces;

namespace ONEVO.Infrastructure.Persistence.Repositories.DevPlatform.Compliance;

/// <summary>
/// Evidence rows joined to the names they belong to. The joins are outer joins and also match the tenant, so a row is
/// never lost because a user was deleted, and never shows a name from another tenant.
/// </summary>
public sealed class EfComplianceEvidenceRepository : IComplianceEvidenceRepository
{
    private readonly ApplicationDbContext _db;

    public EfComplianceEvidenceRepository(ApplicationDbContext db) => _db = db;

    public async Task<(IReadOnlyList<LegalAcceptanceEvidence> Items, int Total)> ListLegalAcceptancesAsync(
        LegalAcceptanceFilter filter, int page, int pageSize, CancellationToken ct = default)
    {
        var records = _db.LegalAcceptanceRecords.AsNoTracking();
        if (filter.TenantId is { } tenantId)
            records = records.Where(r => r.TenantId == tenantId);
        if (filter.DocumentType is { } documentType)
            records = records.Where(r => r.DocumentType == documentType);
        if (filter.DocumentVersion is { } version)
            records = records.Where(r => r.DocumentVersion == version);
        if (filter.From is { } from)
            records = records.Where(r => r.DecidedAt >= from);
        if (filter.To is { } to)
            records = records.Where(r => r.DecidedAt <= to);

        var rows =
            from record in records
            join t in _db.Tenants on record.TenantId equals t.Id into tenants
            from tenant in tenants.DefaultIfEmpty()
            join u in _db.Users on new { record.TenantId, Id = record.UserId } equals new { u.TenantId, u.Id } into users
            from user in users.DefaultIfEmpty()
            select new { record, tenant, user };

        if (filter.Search is { } search)
        {
            if (Guid.TryParse(search, out var userId))
            {
                rows = rows.Where(x => x.record.UserId == userId);
            }
            else
            {
                // The database compares text case-sensitively, so both sides are lowered.
                var term = search.ToLowerInvariant();
                rows = rows.Where(x =>
                    (x.tenant != null && x.tenant.Name.ToLower().Contains(term))
                    || (x.user != null
                        && (x.user.Email.ToLower().Contains(term)
                            || (x.user.FirstName + " " + x.user.LastName).ToLower().Contains(term))));
            }
        }

        var total = await rows.CountAsync(ct);
        var items = await rows
            .OrderByDescending(x => x.record.DecidedAt)
            .ThenByDescending(x => x.record.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new LegalAcceptanceEvidence(
                x.record.Id,
                x.record.DecidedAt,
                x.record.TenantId,
                x.tenant != null ? x.tenant.Name : null,
                x.record.UserId,
                x.user != null ? (x.user.FirstName + " " + x.user.LastName).Trim() : null,
                x.user != null ? x.user.Email : null,
                x.record.DocumentType,
                x.record.DocumentVersion,
                x.record.Decision,
                x.record.Required,
                x.record.IpAddress,
                x.record.UserAgent,
                x.record.Source))
            .ToListAsync(ct);

        return (items, total);
    }

    public async Task<(IReadOnlyList<MonitoringConsentEvidence> Items, int Total)> ListMonitoringConsentsAsync(
        MonitoringConsentFilter filter, int page, int pageSize, CancellationToken ct = default)
    {
        var records = _db.MonitoringPermissionConsents.AsNoTracking();
        if (filter.TenantId is { } tenantId)
            records = records.Where(r => r.TenantId == tenantId);
        if (filter.From is { } from)
            records = records.Where(r => r.AcceptedAt >= from);
        if (filter.To is { } to)
            records = records.Where(r => r.AcceptedAt <= to);

        var rows =
            from record in records
            join t in _db.Tenants on record.TenantId equals t.Id into tenants
            from tenant in tenants.DefaultIfEmpty()
            join e in _db.Employees
                on new { record.TenantId, Id = record.EmployeeId } equals new { e.TenantId, e.Id } into employees
            from employee in employees.DefaultIfEmpty()
            join d in _db.TrayDeviceRegistrations
                on new { record.TenantId, Id = record.DeviceRegistrationId } equals new { d.TenantId, d.Id } into devices
            from device in devices.DefaultIfEmpty()
            select new { record, tenant, employee, device };

        if (filter.Search is { } search)
        {
            if (Guid.TryParse(search, out var employeeId))
            {
                rows = rows.Where(x => x.record.EmployeeId == employeeId);
            }
            else
            {
                // The database compares text case-sensitively, so both sides are lowered.
                var term = search.ToLowerInvariant();
                rows = rows.Where(x =>
                    (x.tenant != null && x.tenant.Name.ToLower().Contains(term))
                    || (x.employee != null
                        && (x.employee.Email.ToLower().Contains(term)
                            || x.employee.EmployeeNumber.ToLower().Contains(term)
                            || (x.employee.FirstName + " " + x.employee.LastName).ToLower().Contains(term))));
            }
        }

        var total = await rows.CountAsync(ct);
        var items = await rows
            .OrderByDescending(x => x.record.AcceptedAt)
            .ThenByDescending(x => x.record.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new MonitoringConsentEvidence(
                x.record.Id,
                x.record.AcceptedAt,
                x.record.TenantId,
                x.tenant != null ? x.tenant.Name : null,
                x.record.EmployeeId,
                x.employee != null ? x.employee.EmployeeNumber : null,
                x.employee != null ? (x.employee.FirstName + " " + x.employee.LastName).Trim() : null,
                x.employee != null ? x.employee.Email : null,
                x.record.DeviceRegistrationId,
                x.device != null ? x.device.DeviceName : null,
                x.device != null ? x.device.DeviceOs : null,
                x.record.ScreenMonitoring,
                x.record.AppTracking,
                x.record.LocationAccess,
                x.record.CameraAccess,
                x.record.Notifications,
                x.record.KeyboardMouse))
            .ToListAsync(ct);

        return (items, total);
    }
}
