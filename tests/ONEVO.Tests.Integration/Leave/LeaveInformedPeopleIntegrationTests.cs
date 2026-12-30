using FluentAssertions;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Domain.Features.Leave.Request.Entities;
using ONEVO.Infrastructure.Persistence.Repositories.Leave.Informing;
using ONEVO.Tests.Integration.MyTeam;
using Xunit;

namespace ONEVO.Tests.Integration.Leave;

/// <summary>Who was told about someone's time off, on SQL Server with the tenant policy on.</summary>
public sealed class LeaveInformedPeopleIntegrationTests
{
    [Fact]
    public async Task A_person_is_recorded_once_per_request_and_other_tenants_never_see_it()
    {
        var helper = await MyTeamDb.CreateAsync();
        var other = await helper.AddTenantAsync();
        Guid requestId, colleague, approver;
        await using (var db = helper.NewContext())
        {
            var away = helper.AddEmployee(db).Id;
            colleague = helper.AddEmployee(db).Id;
            approver = helper.AddEmployee(db).Id;
            requestId = helper.AddApprovedLeave(db, away, helper.AddLeaveType(db), new DateOnly(2027, 1, 5), new DateOnly(2027, 1, 7)).Id;
            await db.SaveChangesAsync();
        }
        LeaveRequestInformedPerson Row() => new()
        {
            Id = Guid.NewGuid(), TenantId = helper.TenantId, LeaveRequestId = requestId, EmployeeId = colleague, InformedByEmployeeId = approver,
        };

        await using (var db = helper.NewTenantContext())
        {
            var repository = new EfLeaveInformedPeopleRepository(db);
            await repository.AddAsync([Row()]);
            await repository.SaveChangesAsync();
            (await repository.ListAsync(helper.TenantId, requestId)).Should().ContainSingle(p => p.EmployeeId == colleague);
        }

        await using (var db = helper.NewTenantContext())
        {
            var repository = new EfLeaveInformedPeopleRepository(db);
            await repository.AddAsync([Row()]);
            await repository.Invoking(r => r.SaveChangesAsync()).Should().ThrowAsync<UniqueConstraintConflictException>();
        }

        // Asks for the first tenant's rows while connected as the other one: the database policy hides them.
        await using var foreign = helper.NewTenantContext(other.TenantId);
        (await new EfLeaveInformedPeopleRepository(foreign).ListAsync(helper.TenantId, requestId)).Should().BeEmpty();
    }
}
