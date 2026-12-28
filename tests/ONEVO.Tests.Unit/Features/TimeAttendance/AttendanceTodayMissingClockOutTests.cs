using FluentAssertions;
using Moq;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Monitoring.ActivityMonitoring.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

/// <summary>
/// Proves that a session left open from a prior day (the employee forgot to clock out) is
/// surfaced on the NEXT day's Today response, even though that day's own attendance row hasn't
/// been created yet - this is what lets the app prompt the employee before they clock in again.
/// </summary>
public sealed class AttendanceTodayMissingClockOutTests
{
    private static readonly Guid TenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid UserId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid EmployeeId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
    private static readonly Guid LegalEntityId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private static readonly DateTimeOffset UtcNow = new(2026, 8, 21, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Today_StalePriorDayOpenSession_SurfacesMissingClockOutAttention()
    {
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 19), ActualStart = UtcNow.AddHours(-38), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var fixture = CreateFixture(todayRecord: null, openRecordFromPriorDay: openRecord);

        var result = await fixture.Service.GetTodayAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.AttentionType.Should().Be("missing_clock_out");
        result.Value.AttentionSeverity.Should().Be("critical");
        result.Value.AttentionLabel.Should().Contain("Aug 19");
        result.Value.AttentionWorkDate.Should().Be(new DateOnly(2026, 8, 19));
        result.Value.PreviousOpenSession.Should().Be(
            new AttendancePreviousOpenSession(new DateOnly(2026, 8, 19), openRecord.ActualStart!.Value, false));
        // Today's own day is untouched: the employee can still clock in today.
        result.Value.WorkDate.Should().Be(new DateOnly(2026, 8, 21));
        result.Value.CanClockIn.Should().BeTrue();
        result.Value.CanClockOut.Should().BeFalse();
    }

    [Fact]
    public async Task Today_StalePriorDayWithPendingClockOutCorrection_MarksCorrectionPending()
    {
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 18), ActualStart = UtcNow.AddHours(-72), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var fixture = CreateFixture(todayRecord: null, openRecordFromPriorDay: openRecord, clockOutCorrectionPending: true);

        var result = await fixture.Service.GetTodayAsync();

        result.Value!.PreviousOpenSession!.WorkDate.Should().Be(new DateOnly(2026, 8, 18));
        result.Value.PreviousOpenSession.CorrectionPending.Should().BeTrue();
    }

    [Fact]
    public async Task Today_ClockedInTodayWhilePriorDayStillOpen_StillSurfacesPriorDay()
    {
        // Today's open session is the most recent open row; the forgotten one must not disappear behind it.
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 19), ActualStart = UtcNow.AddHours(-48), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var todayRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 21), ActualStart = UtcNow.AddHours(-1), ActualEnd = null,
            Status = AttendanceRecord.StatusOnTime
        };
        var fixture = CreateFixture(todayRecord, openRecord);

        var result = await fixture.Service.GetTodayAsync();

        result.Value!.WorkDate.Should().Be(new DateOnly(2026, 8, 21));
        result.Value.CanClockOut.Should().BeTrue();
        result.Value.PreviousOpenSession!.WorkDate.Should().Be(new DateOnly(2026, 8, 19));
        result.Value.AttentionType.Should().Be("missing_clock_out");
    }

    [Fact]
    public async Task Today_RecentOvernightSessionStillWithinThreshold_DoesNotSurfaceMissingClockOut()
    {
        // Started at 11pm the prior day, it's now 9am - only 10 hours, well within a plausible
        // single overnight shift. Must not be flagged as forgotten.
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 20), ActualStart = UtcNow.AddHours(-10), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var fixture = CreateFixture(todayRecord: null, openRecordFromPriorDay: openRecord);

        var result = await fixture.Service.GetTodayAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.AttentionType.Should().NotBe("missing_clock_out");
        result.Value.AttentionWorkDate.Should().BeNull();
        result.Value.PreviousOpenSession.Should().BeNull();
    }

    [Fact]
    public async Task Today_SessionOpenAcrossMidnight_StaysClockedInOnItsOwnWorkDay()
    {
        // Clocked in yesterday at 23:00, it's now 09:00 - midnight must not end the session.
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 20), ActualStart = UtcNow.AddHours(-10), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var fixture = CreateFixture(todayRecord: null, openRecordFromPriorDay: openRecord);

        var result = await fixture.Service.GetTodayAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value!.WorkDate.Should().Be(new DateOnly(2026, 8, 20));
        result.Value.ClockInAt.Should().Be(openRecord.ActualStart);
        result.Value.ClockOutAt.Should().BeNull();
        result.Value.CanClockOut.Should().BeTrue();
        result.Value.CanClockIn.Should().BeFalse();
        result.Value.TotalWorkedMinutes.Should().Be(600);
    }

    [Fact]
    public async Task Context_SessionOpenAcrossMidnight_UsesSessionDayAndCoversBreaksAfterMidnight()
    {
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 20), ActualStart = UtcNow.AddHours(-10), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var fixture = CreateFixture(todayRecord: null, openRecordFromPriorDay: openRecord);

        var context = (await fixture.Service.ResolveContextAsync()).Value!;

        context.WorkDate.Should().Be(new DateOnly(2026, 8, 20));
        context.LocalDayWindow.Start.Should().Be(new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero));
        context.LocalDayWindow.End.Should().Be(new DateTimeOffset(2026, 8, 22, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Context_PriorDaySessionPastThreshold_FallsBackToCalendarDay()
    {
        var openRecord = new AttendanceRecord
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            Date = new DateOnly(2026, 8, 20), ActualStart = UtcNow.AddHours(-16), ActualEnd = null,
            Status = AttendanceRecord.StatusActive
        };
        var fixture = CreateFixture(todayRecord: null, openRecordFromPriorDay: openRecord);

        var context = (await fixture.Service.ResolveContextAsync()).Value!;

        context.WorkDate.Should().Be(new DateOnly(2026, 8, 21));
        context.LocalDayWindow.Start.Should().Be(new DateTimeOffset(2026, 8, 21, 0, 0, 0, TimeSpan.Zero));
    }

    private static Fixture CreateFixture(
        AttendanceRecord? todayRecord,
        AttendanceRecord? openRecordFromPriorDay,
        bool clockOutCorrectionPending = false)
    {
        var currentUser = new Mock<ICurrentUser>();
        currentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
        currentUser.SetupGet(x => x.TenantId).Returns(TenantId);
        currentUser.SetupGet(x => x.UserId).Returns(UserId);

        var onsiteWorkModeId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var employee = new Employee
        {
            Id = EmployeeId, UserId = UserId, TenantId = TenantId,
            LegalEntityId = LegalEntityId, WorkModeId = onsiteWorkModeId
        };
        var legalEntity = new LegalEntity
        {
            Id = LegalEntityId, TenantId = TenantId, Timezone = "UTC",
            StandardWorkingDays = "[1,2,3,4,5]",
            WorkStartTime = new(9, 0), WorkEndTime = new(17, 0),
            BreakDurationMinutes = 30
        };
        var employees = new Mock<IEmployeeRepository>();
        employees.Setup(x => x.GetDefaultForUserAsync(TenantId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(employee);
        var legalEntities = new Mock<ILegalEntityRepository>();
        legalEntities.Setup(x => x.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(legalEntity);

        var policy = new ClockInPolicy
        {
            Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId,
            ScopeType = ClockInPolicy.ScopeFullCompany, EffectiveFrom = new(2026, 1, 1)
        };
        var policies = new Mock<IClockInPolicyRepository>();
        policies.Setup(x => x.ListByLegalEntityAsync(TenantId, LegalEntityId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync([policy]);

        var attendance = new Mock<IAttendanceReadRepository>();
        attendance.Setup(x => x.GetRecordAsync(TenantId, EmployeeId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(todayRecord);
        if (openRecordFromPriorDay is not null)
            attendance.Setup(x => x.GetRecordAsync(TenantId, EmployeeId, openRecordFromPriorDay.Date, It.IsAny<CancellationToken>()))
                .ReturnsAsync(openRecordFromPriorDay);
        attendance.Setup(x => x.GetAnyOpenRecordAsync(TenantId, EmployeeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(todayRecord is { ActualStart: not null, ActualEnd: null } ? todayRecord : openRecordFromPriorDay);
        attendance.Setup(x => x.GetOldestOpenRecordBeforeAsync(TenantId, EmployeeId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid _, DateOnly before, CancellationToken _) =>
                openRecordFromPriorDay is not null && openRecordFromPriorDay.Date < before ? openRecordFromPriorDay : null);
        var corrections = new Mock<IAttendanceCorrectionRepository>();
        if (openRecordFromPriorDay is not null)
            corrections.Setup(x => x.HasPendingForRecordAsync(
                    TenantId, EmployeeId, openRecordFromPriorDay.Id, AttendanceCorrection.TypeClockOut, It.IsAny<CancellationToken>()))
                .ReturnsAsync(clockOutCorrectionPending);
        attendance.Setup(x => x.ListBreaksAsync(TenantId, EmployeeId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var authority = new Mock<IEmployeeAuthorityResolver>();
        authority.Setup(x => x.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeAuthorityVisibilityScope(UserId, LegalEntityId, true, [EmployeeId]));

        var workModes = new Mock<IWorkModeRepository>();
        workModes.Setup(x => x.GetByIdAsync(TenantId, onsiteWorkModeId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkMode
            {
                Id = onsiteWorkModeId, TenantId = TenantId, LegalEntityId = LegalEntityId,
                Name = "Onsite", IsActive = true
            });

        var dateTime = new Mock<IDateTimeProvider>();
        dateTime.SetupGet(x => x.UtcNow).Returns(UtcNow);

        var workAreaChangeRequests = new Mock<IWorkAreaChangeRequestRepository>();
        workAreaChangeRequests.Setup(x => x.GetApprovedForDateAsync(
                TenantId, LegalEntityId, EmployeeId, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ONEVO.Domain.Features.TimeAttendance.Entities.WorkAreaChangeRequest?)null);

        var expectedWorkAreas = new ExpectedWorkAreaResolver(
            dateTime.Object, workModes.Object, workAreaChangeRequests.Object);

        var toggles = new Mock<IMonitoringToggleResolver>();

        var service = new AttendanceTodayStateService(
            currentUser.Object, dateTime.Object, employees.Object, legalEntities.Object,
            policies.Object, attendance.Object, authority.Object, expectedWorkAreas,
            workModes.Object, toggles.Object, FakeWorkScheduleProvider.None(),
            corrections: corrections.Object);

        return new Fixture(service);
    }

    private sealed record Fixture(AttendanceTodayStateService Service);
}
