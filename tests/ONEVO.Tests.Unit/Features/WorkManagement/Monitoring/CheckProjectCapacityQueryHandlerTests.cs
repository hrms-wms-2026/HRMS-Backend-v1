using Moq;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.WorkManagement.Monitoring.Queries.CheckProjectCapacity;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Lookups;
using Xunit;

namespace ONEVO.Tests.Unit.Features.WorkManagement.Monitoring;

public class CheckProjectCapacityQueryHandlerTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid CallerId = Guid.NewGuid();
    private static readonly DateOnly Mon5 = new(2026, 10, 5);
    private static readonly DateOnly Fri16 = new(2026, 10, 16);

    private readonly Mock<ICurrentUser> _user = new();
    private readonly Mock<IEmployeeRepository> _employees = new();
    private readonly Mock<ILegalEntityRepository> _legalEntities = new();

    public CheckProjectCapacityQueryHandlerTests()
    {
        _user.SetupGet(x => x.IsAuthenticated).Returns(true);
        _user.SetupGet(x => x.TenantId).Returns(TenantId);
        _user.SetupGet(x => x.UserId).Returns(UserId);
        _employees.Setup(x => x.GetByUserIdAsync(TenantId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Employee { Id = CallerId, TenantId = TenantId, EmploymentStatusId = EmploymentStatusIds.Active });
    }

    private CheckProjectCapacityQueryHandler Handler() => new(_user.Object, _employees.Object, _legalEntities.Object);

    [Fact]
    public async Task MembersPlusCaller_TimesWorkingDays_TimesDailyHours()
    {
        // No Legal Entity work window -> 8h Mon-Fri. 3 picked + the caller = 4 people x 10 days x 8h = 320h.
        var result = await Handler().Handle(new CheckProjectCapacityQuery(Mon5, Fri16, [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()]), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Value!.MemberCount);
        Assert.Equal(10, result.Value.WorkingDays);
        Assert.Equal(8m, result.Value.DailyHours);
        Assert.Equal(320m, result.Value.MaxAllocatedHours);
    }

    [Fact]
    public async Task CallerPickedAsMember_IsCountedOnce()
    {
        var result = await Handler().Handle(new CheckProjectCapacityQuery(Mon5, Fri16, [CallerId, CallerId]), default);

        Assert.Equal(1, result.Value!.MemberCount);
        Assert.Equal(80m, result.Value.MaxAllocatedHours);
    }

    [Fact]
    public async Task UsesThePrimaryLegalEntitysWorkWindow()
    {
        // 09:00-17:30 minus a 30 min break = 8h; Mon-Sat -> 11 working days in Mon5..Fri16.
        _legalEntities.Setup(x => x.GetPrimaryByTenantIdAsync(TenantId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LegalEntity
            {
                WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(17, 30), BreakDurationMinutes = 30,
                StandardWorkingDays = "[1,2,3,4,5,6]"
            });

        var result = await Handler().Handle(new CheckProjectCapacityQuery(Mon5, Fri16, null), default);

        Assert.Equal(11, result.Value!.WorkingDays);
        Assert.Equal(88m, result.Value.MaxAllocatedHours);
    }

    [Fact]
    public async Task EndBeforeStart_IsRejected()
    {
        var result = await Handler().Handle(new CheckProjectCapacityQuery(Fri16, Mon5, null), default);

        Assert.False(result.IsSuccess);
        Assert.Equal(422, result.StatusCode);
    }

    [Fact]
    public async Task NoActiveEmployee_IsForbidden()
    {
        _employees.Setup(x => x.GetByUserIdAsync(TenantId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);

        var result = await Handler().Handle(new CheckProjectCapacityQuery(Mon5, Fri16, null), default);

        Assert.Equal(403, result.StatusCode);
    }
}
