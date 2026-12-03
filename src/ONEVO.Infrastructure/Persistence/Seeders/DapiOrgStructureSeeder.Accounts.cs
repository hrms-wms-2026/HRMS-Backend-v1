using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Infrastructure.Persistence.Seeders;

public sealed partial class DapiOrgStructureSeeder
{
    /// <summary>
    /// Places the tenant owner (created by DevSmokeTestTenantSeeder) in the top position and
    /// fills a minimal profile. The owner keeps the "Tenant Owner" role from
    /// DevSmokeTestTenantSeeder, so no role is assigned here.
    /// </summary>
    private static async Task PlaceOwnerAsync(
        ApplicationDbContext db,
        Dictionary<string, Guid> departmentIdByCode,
        Dictionary<string, Guid> positionIdByCode,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var owner = await db.Employees.FirstOrDefaultAsync(e => e.UserId == DapiOwnerUserId, ct);
        if (owner is null)
        {
            return;
        }

        owner.Phone ??= "+94771234001";
        owner.DateOfBirth ??= new DateOnly(1980, 6, 15);
        owner.Gender ??= "Male";
        owner.UpdatedAt = now;

        await SeedEmployeeAddressAsync(
            db, "owner", owner.Id, "1 Independence Avenue", "Colombo", now, ct);
        await SeedEmergencyContactAsync(
            db, "owner", owner.Id, "Anusha Dapi", "Spouse", "+94771234090", ct);

        var ownerPosition = DapiOrgStructureData.Positions
            .Single(p => p.Code == DapiOrgStructureData.OwnerPosition);
        var usesSeededPlacement = await SeedPositionAssignmentAsync(
            db, "owner", owner.Id, positionIdByCode[ownerPosition.Code],
            new DateOnly(2023, 1, 1), ct);
        if (usesSeededPlacement)
        {
            owner.DepartmentId = departmentIdByCode[ownerPosition.DepartmentCode];
        }
    }

    private static async Task SeedEmployeeAddressAsync(
        ApplicationDbContext db,
        string personKey,
        Guid employeeId,
        string addressLine,
        string city,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var id = DeterministicGuid($"dapi-org:address:{personKey}");
        // IgnoreQueryFilters: editing personal info soft-deletes the seeded row (ReplaceAddresses),
        // and re-inserting the same deterministic id would hit pk_employee_addresses.
        if (await db.EmployeeAddresses.IgnoreQueryFilters().AnyAsync(a => a.TenantId == DapiTenantId && a.Id == id, ct))
        {
            return;
        }

        var addressJson = JsonSerializer.Serialize(new
        {
            line1 = addressLine,
            city,
            country = "LK"
        });

        db.EmployeeAddresses.Add(new EmployeeAddress
        {
            Id = id,
            TenantId = DapiTenantId,
            EmployeeId = employeeId,
            AddressType = "current",
            AddressJson = addressJson,
            IsPrimary = true,
            CreatedById = DapiOwnerUserId,
            CreatedAt = now
        });
    }

    private static async Task SeedEmergencyContactAsync(
        ApplicationDbContext db,
        string personKey,
        Guid employeeId,
        string name,
        string relationship,
        string phone,
        CancellationToken ct)
    {
        var id = DeterministicGuid($"dapi-org:emergency-contact:{personKey}");
        // IgnoreQueryFilters: a soft-deleted seeded contact still owns this deterministic id.
        if (await db.EmployeeEmergencyContacts.IgnoreQueryFilters().AnyAsync(c => c.TenantId == DapiTenantId && c.Id == id, ct))
        {
            return;
        }

        db.EmployeeEmergencyContacts.Add(new EmployeeEmergencyContact
        {
            Id = id,
            TenantId = DapiTenantId,
            EmployeeId = employeeId,
            Name = name,
            Relationship = relationship,
            Phone = phone,
            IsPrimary = true,
            CreatedById = DapiOwnerUserId,
            CreatedAt = DateTimeOffset.UtcNow
        });
    }
}
