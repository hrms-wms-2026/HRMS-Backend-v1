using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ONEVO.Application.Features.TimeAttendance.Exemptions;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;
using Xunit;

namespace ONEVO.Tests.Integration.Features.TimeAttendance;

/// <summary>The exemption history against real SQL Server: its queries, the work mode write path, and tenant isolation.</summary>
public sealed class ClockInExemptionIntegrationTests(AttendanceCorrectionsIntegrationTestsFixture fixture)
    : IClassFixture<AttendanceCorrectionsIntegrationTestsFixture>
{
    [Fact]
    public async Task WorkModeWithoutClockIn_ExemptsItsEmployees_AndOnlyTheirTenantSeesIt()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var exemptions = scope.ServiceProvider.GetRequiredService<IClockInExemptionService>();
        var ct = CancellationToken.None;

        (await db.TimeAttendanceWorkModes.Where(m => m.TenantId == fixture.TenantAId).ToListAsync(ct))
            .Should().NotBeEmpty().And.OnlyContain(m => m.ClockInRequired, "clock-in is required unless HR turns it off");

        var mode = await db.TimeAttendanceWorkModes.FirstAsync(m => m.TenantId == fixture.TenantAId && m.LegalEntityId == fixture.LegalEntityAId, ct);
        mode.ClockInRequired = false;
        var employee = await db.Employees.SingleAsync(e => e.Id == fixture.RequesterAEmployeeId, ct);
        employee.WorkModeId = mode.Id;
        await db.SaveChangesAsync(ct);

        await exemptions.ApplyToWorkModeEmployeesAsync(mode, fixture.RequesterAUserId, ct);
        await db.SaveChangesAsync(ct);

        db.ChangeTracker.Clear();
        (await db.TimeAttendanceWorkModes.SingleAsync(m => m.Id == mode.Id, ct)).ClockInRequired.Should().BeFalse();
        var row = await db.ClockInExemptions.AsNoTracking().SingleAsync(x => x.EmployeeId == employee.Id, ct);
        row.EndsOn.Should().BeNull();
        var lookup = await new EfClockInExemptionRepository(db)
            .LoadAsync(fixture.TenantAId, [employee.Id], row.StartsOn.AddDays(-7), row.StartsOn.AddDays(7), ct);
        lookup.IsExempt(employee.Id, row.StartsOn).Should().BeTrue();
        lookup.IsExempt(employee.Id, row.StartsOn.AddDays(-1)).Should().BeFalse();

        await using var tenantA = fixture.CreateAppRoleScopedContext(fixture.TenantAId);
        (await tenantA.ClockInExemptions.IgnoreQueryFilters().AnyAsync(x => x.Id == row.Id, ct)).Should().BeTrue();
        await using var tenantB = fixture.CreateAppRoleScopedContext(fixture.TenantBId);
        (await tenantB.ClockInExemptions.IgnoreQueryFilters().AnyAsync(ct)).Should().BeFalse();
    }
}
