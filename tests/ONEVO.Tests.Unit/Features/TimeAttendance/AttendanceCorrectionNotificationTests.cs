using FluentAssertions;
using Moq;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Commands.AttendanceCorrections;
using ONEVO.Application.Features.TimeAttendance.DTOs.Responses;
using ONEVO.Application.Features.TimeAttendance.Queries.AttendanceCorrections;
using ONEVO.Application.Features.TimeAttendance.RepositoryInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using ONEVO.Tests.Unit.Fakes;
using CoreEmployeeRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;
using ONEVO.Tests.Unit.Features.TimeAttendance.Schedules;

namespace ONEVO.Tests.Unit.Features.TimeAttendance;

public sealed class AttendanceCorrectionNotificationTests
{
    [Fact]
    public async Task Request_WhenApprovalRequired_CreatesApproverNotificationInsideTransaction()
    {
        var fixture = new Fixture(approvalRequired: true);

        var result = await fixture.Workflow.RequestAsync(fixture.Request(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AttendanceCorrection.StatusPending);
        result.Value.ApprovalRequired.Should().BeTrue();
        fixture.AddedCorrection!.ApprovalRequired.Should().BeTrue();
        fixture.UnitOfWork.TransactionCallCount.Should().Be(1);
        fixture.UnitOfWork.IsInTransaction.Should().BeFalse();
        fixture.NotificationWasCreatedInsideTransaction.Should().BeTrue();
        fixture.Notifications.Should().ContainSingle(x =>
            x.RecipientUserId == fixture.ApproverUserId
            && x.TemplateCode == "attendance_correction_request_created"
            && x.RelatedEntityType == "inbox:attendance:correction"
            && x.RelatedEntityId == result.Value.Id);
    }

    [Fact]
    public async Task Request_WhenApprovalRequired_EnqueuesInboxChangedForApproverAndRequesterBeforeTheSave()
    {
        var fixture = new Fixture(approvalRequired: true);

        var result = await fixture.Workflow.RequestAsync(fixture.Request(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        fixture.Order.Should().Equal("inbox", "save");
        fixture.InboxRecipients.Should().BeEquivalentTo([fixture.ApproverEmployeeId, fixture.EmployeeId]);
        fixture.InboxItem.Should().Be(new ONEVO.Application.Features.Conversations.Contracts.ItemRef("attendance", "correction", result.Value!.Id));
    }

    [Fact]
    public async Task Request_ResponseIncludesLegalEntityTimezone()
    {
        var fixture = new Fixture(approvalRequired: true, timezone: "Asia/Colombo");

        var result = await fixture.Workflow.RequestAsync(fixture.Request(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Timezone.Should().Be("Asia/Colombo");
    }

    [Fact]
    public async Task ApprovalInboxRowsIncludeLegalEntityTimezoneWithoutTenantId()
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true, timezone: "Asia/Colombo");
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.ListApprovalInboxAsync(
                fixture.TenantId, fixture.LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(),
                It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { pending });
        fixture.Attendance.Setup(x => x.ListEmployeeIdentitiesAsync(
                fixture.TenantId, fixture.LegalEntityId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, AttendanceHistoryEmployee>
            {
                [fixture.EmployeeId] = new(fixture.EmployeeId, "Alex Employee", "E-1", null, null, null)
            });

        var result = await fixture.Workflow.ListApprovalsAsync(
            new ListAttendanceCorrectionApprovalsQuery(null, null, "pending"), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle();
        result.Value![0].Timezone.Should().Be("Asia/Colombo");
        typeof(AttendanceCorrectionResponse).GetProperty("TenantId").Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Invalid/Timezone")]
    public async Task Reject_WhenLegalEntityTimezoneIsMissingOrInvalid_FallsBackToUtc(string? timezone)
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true, timezone: timezone);
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var result = await fixture.Workflow.RejectAsync(
            new RejectAttendanceCorrectionCommand(pending.Id, "Please provide more detail."), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Timezone.Should().Be("UTC");
    }

    [Fact]
    public async Task Request_WhenAutoApproved_DoesNotCreateApprovalRequestNotification()
    {
        var fixture = new Fixture(approvalRequired: false);

        var result = await fixture.Workflow.RequestAsync(fixture.Request(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AttendanceCorrection.StatusApproved);
        result.Value.ApprovalRequired.Should().BeFalse();
        fixture.AddedCorrection!.ApprovalRequired.Should().BeFalse();
        fixture.Notifications.Should().NotContain(x =>
            x.TemplateCode == "attendance_correction_request_created");
        fixture.Authority.Verify(x => x.ResolveApproverAsync(
            It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Approve_NotifiesRequesterAndAppliesCorrectionInSameTransaction()
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        fixture.Attendance.Setup(x => x.GetTrackedRecordAsync(
                fixture.TenantId, fixture.EmployeeId, fixture.WorkDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(fixture.Record);

        var result = await fixture.Workflow.ApproveAsync(
            new ApproveAttendanceCorrectionCommand(pending.Id, "Approved."), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AttendanceCorrection.StatusApproved);
        result.Value.ApprovalRequired.Should().BeTrue();
        fixture.Record.ActualStart.Should().Be(pending.RequestedClockInAt);
        fixture.Notifications.Should().ContainSingle(x =>
            x.RecipientUserId == fixture.RequesterUserId
            && x.TemplateCode == "attendance_correction_request_decided"
            && x.RelatedEntityId == pending.Id);
        fixture.UnitOfWork.TransactionCallCount.Should().Be(1);
    }

    [Theory]
    [InlineData(false)] // the fixture legal entity starts at midnight (new TimeOnly(9, 0) is 9 ticks): 09:15 is late
    [InlineData(true)]  // the employee's own 10:00 start: 09:15 is on time
    public async Task Approve_UsesTheSubjectEmployeesScheduleForThatDate(bool hasOwnSchedule)
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
        if (hasOwnSchedule)
            fixture.Schedules.Add(fixture.EmployeeId, fixture.WorkDate.AddDays(-7), new TimeOnly(10, 0), new TimeOnly(18, 0), 30, 1, 2, 3, 4, 5);
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var result = await fixture.Workflow.ApproveAsync(
            new ApproveAttendanceCorrectionCommand(pending.Id, "Approved."), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        if (hasOwnSchedule)
            fixture.Record.LateMinutes.Should().Be(0);
        else
            fixture.Record.LateMinutes.Should().BeGreaterThan(0);
        fixture.Schedules.LastEmployeeIds.Should().Equal(fixture.EmployeeId);
    }

    [Theory]
    [InlineData(AttendanceCorrection.TypeClockOut, true)]
    [InlineData(AttendanceCorrection.TypeClockIn, false)]
    public async Task Approve_AClockOutCorrection_ResolvesThatDaysOpenMissingClockOutAlertAsExcused(string type, bool resolves)
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
        var pending = fixture.PendingCorrection();
        pending.CorrectionType = type;
        if (type == AttendanceCorrection.TypeClockOut)
        {
            pending.RequestedClockInAt = null;
            pending.RequestedClockOutAt = new DateTimeOffset(2026, 8, 24, 17, 30, 0, TimeSpan.Zero);
            fixture.Record.ActualStart = new DateTimeOffset(2026, 8, 24, 9, 0, 0, TimeSpan.Zero);
        }
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        fixture.Attendance.Setup(x => x.GetTrackedRecordAsync(fixture.TenantId, fixture.EmployeeId, fixture.WorkDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(fixture.Record);
        var alert = new ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlert
        {
            Id = Guid.NewGuid(), TenantId = fixture.TenantId, EmployeeId = fixture.EmployeeId, WorkDate = fixture.WorkDate,
            SignalKey = ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertSignals.MissingClockOuts
        };
        fixture.Alerts.Setup(x => x.FindOpenAsync(fixture.TenantId, fixture.EmployeeId, fixture.WorkDate,
                ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertSignals.MissingClockOuts, It.IsAny<CancellationToken>()))
            .ReturnsAsync(alert);

        var result = await fixture.Workflow.ApproveAsync(new ApproveAttendanceCorrectionCommand(pending.Id, null), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        if (resolves)
        {
            alert.Status.Should().Be(ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertStatuses.Resolved);
            alert.Outcome.Should().Be(ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertOutcomes.Excused);
            alert.Note.Should().Be("corrected");
            alert.ResolvedByEmployeeId.Should().Be(fixture.ApproverEmployeeId);
            alert.ResolvedAt.Should().NotBeNull();
        }
        else
        {
            alert.Status.Should().Be(ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlertStatuses.Open);
            fixture.Alerts.Verify(x => x.FindOpenAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Fact]
    public async Task Approve_WithEditedValues_AppliesTheApproverValuesAndKeepsWhatWasRequested()
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        fixture.Attendance.Setup(x => x.GetTrackedRecordAsync(fixture.TenantId, fixture.EmployeeId, fixture.WorkDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(fixture.Record);
        var edited = new DateTimeOffset(2026, 8, 24, 9, 5, 0, TimeSpan.Zero);

        var result = await fixture.Workflow.ApproveAsync(new ApproveAttendanceCorrectionCommand(pending.Id, null,
            new AttendanceCorrectionEditedValues(edited, null, null)), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        fixture.Record.ActualStart.Should().Be(edited);
        pending.ApprovedClockInAt.Should().Be(edited);
        pending.RequestedClockInAt.Should().Be(new DateTimeOffset(2026, 8, 24, 9, 15, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Approve_WithEditedValuesThatBreakTheRequestRules_Is422AndNothingIsApplied()
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        fixture.Attendance.Setup(x => x.GetTrackedRecordAsync(fixture.TenantId, fixture.EmployeeId, fixture.WorkDate, It.IsAny<CancellationToken>()))
            .ReturnsAsync(fixture.Record);
        var originalStart = fixture.Record.ActualStart;

        // A clock-in correction without a clock-in time fails the same rule a new request does.
        var result = await fixture.Workflow.ApproveAsync(new ApproveAttendanceCorrectionCommand(pending.Id, null,
            new AttendanceCorrectionEditedValues(null, null, null)), CancellationToken.None);

        result.StatusCode.Should().Be(422);
        pending.Status.Should().Be(AttendanceCorrection.StatusPending);
        pending.ApprovedClockInAt.Should().BeNull();
        fixture.Record.ActualStart.Should().Be(originalStart);
    }

    [Fact]
    public async Task Reject_NotifiesRequesterWithoutMutatingAttendanceRecord()
    {
        var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
        var pending = fixture.PendingCorrection();
        var originalStart = fixture.Record.ActualStart;
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var result = await fixture.Workflow.RejectAsync(
            new RejectAttendanceCorrectionCommand(pending.Id, "Please provide more detail."), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AttendanceCorrection.StatusRejected);
        result.Value.ApprovalRequired.Should().BeTrue();
        fixture.Record.ActualStart.Should().Be(originalStart);
        fixture.Notifications.Should().ContainSingle(x =>
            x.RecipientUserId == fixture.RequesterUserId
            && x.TemplateCode == "attendance_correction_request_decided");
    }

    [Fact]
    public async Task Cancel_PreservesApprovalRequiredSnapshot()
    {
        var fixture = new Fixture(approvalRequired: true);
        var pending = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.GetTrackedByIdAsync(fixture.TenantId, pending.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var result = await fixture.Workflow.CancelAsync(
            new CancelAttendanceCorrectionCommand(pending.Id), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Status.Should().Be(AttendanceCorrection.StatusCancelled);
        result.Value.ApprovalRequired.Should().BeTrue();
    }

    [Fact]
    public async Task ListMy_DoesNotRecalculateApprovalRequirementFromCurrentPolicy()
    {
        var fixture = new Fixture(approvalRequired: true);
        var correction = fixture.PendingCorrection();
        correction.Status = AttendanceCorrection.StatusApproved;
        correction.ApprovalRequired = true;
        fixture.Policies.Setup(x => x.ListByLegalEntityAsync(fixture.TenantId, fixture.LegalEntityId, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { fixture.CreatePolicy(approvalRequired: false) });
        fixture.Corrections.Setup(x => x.ListMyAsync(fixture.TenantId, fixture.EmployeeId,
                It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<string?>(),
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new[] { correction }, 1));

        var result = await fixture.Workflow.ListMyAsync(
            new ListMyAttendanceCorrectionsQuery(null, null, null, new PagedRequest()), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Should().ContainSingle();
        result.Value.Items[0].ApprovalRequired.Should().BeTrue();
    }

    [Fact]
    public async Task ListMy_AppliesPagingAndReturnsPagedResult()
    {
        var fixture = new Fixture(approvalRequired: false);
        var correction = fixture.PendingCorrection();
        fixture.Corrections.Setup(x => x.ListMyAsync(fixture.TenantId, fixture.EmployeeId,
                It.IsAny<DateOnly?>(), It.IsAny<DateOnly?>(), It.IsAny<string?>(),
                20, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new[] { correction }, 33));

        var result = await fixture.Workflow.ListMyAsync(
            new ListMyAttendanceCorrectionsQuery(null, null, null, new PagedRequest { PageNumber = 2, PageSize = 20 }),
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Items.Should().ContainSingle();
        result.Value.PageNumber.Should().Be(2);
        result.Value.TotalCount.Should().Be(33);
        result.Value.TotalPages.Should().Be(2);
    }

    [Fact]
    public async Task Request_WhenValidationFails_DoesNotCreateCorrectionOrNotification()
    {
        var fixture = new Fixture(approvalRequired: true);

        var result = await fixture.Workflow.RequestAsync(
            fixture.Request() with { Reason = " " }, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(400);
        fixture.Corrections.Verify(x => x.AddAsync(It.IsAny<AttendanceCorrection>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Notifications.Should().BeEmpty();
        fixture.Corrections.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Request_WhenApproverResolutionFails_DoesNotCreateCorrectionOrNotification()
    {
        var fixture = new Fixture(approvalRequired: true);
        fixture.Authority.Setup(x => x.ResolveApproverAsync(
                It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<EmployeeApprovalRoute>.UnprocessableEntity("No eligible approver."));

        var result = await fixture.Workflow.RequestAsync(fixture.Request(), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.StatusCode.Should().Be(409);
        fixture.Corrections.Verify(x => x.AddAsync(It.IsAny<AttendanceCorrection>(), It.IsAny<CancellationToken>()), Times.Never);
        fixture.Notifications.Should().BeEmpty();
        fixture.Corrections.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SuggestedTimes_UseWorkHoursAndTheCallersApprovedLeave()
    {
        var fixture = new Fixture(approvalRequired: true, timezone: "Asia/Colombo");
        var day = fixture.WorkDate.AddDays(-3);
        fixture.Leave.Setup(x => x.ListApprovedCoveringAsync(fixture.TenantId,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == fixture.EmployeeId), day.AddDays(-1), day.AddDays(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new ONEVO.Domain.Features.Leave.Request.Entities.LeaveRequest
            {
                StartAt = new DateTimeOffset(2026, 8, 21, 14, 15, 0, TimeSpan.FromMinutes(330)),
                EndAt = new DateTimeOffset(2026, 8, 21, 17, 0, 0, TimeSpan.FromMinutes(330))
            }]);

        var result = await fixture.Workflow.GetSuggestedTimesAsync(new GetSuggestedCorrectionTimesQuery(day), CancellationToken.None);

        result.Value.Should().Be(new AttendanceCorrectionSuggestedTimesResponse(day, "09:00", "14:15"));
    }

    [Fact]
    public async Task SuggestedTimes_ForToday_LeaveOutATimeThatHasNotHappenedYet()
    {
        // It is 10:00 and the work day is 09:00-17:00.
        var fixture = new Fixture(approvalRequired: true);

        var result = await fixture.Workflow.GetSuggestedTimesAsync(
            new GetSuggestedCorrectionTimesQuery(fixture.WorkDate), CancellationToken.None);

        result.Value.Should().Be(new AttendanceCorrectionSuggestedTimesResponse(fixture.WorkDate, "09:00", null));
    }

    private static readonly DateOnly MissedDay = new(2026, 8, 21);

    private static DateTimeOffset On(int hour, int minute = 0) => new(2026, 8, 21, hour, minute, 0, TimeSpan.Zero);

    private static EnterMissedClockOutCommand Missed(Fixture fixture, DateTimeOffset? at = null)
        => new(fixture.EmployeeId, MissedDay, at ?? On(17), "Left without clocking out.");

    [Fact]
    public async Task EnterMissedClockOut_WithoutARequest_SetsTheDayRecordsWhoDidItAndTellsTheEmployee()
    {
        var fixture = Fixture.ForMissedClockOut(out var record);
        var alert = new ONEVO.Domain.Features.TimeAttendance.Alerts.AttendanceAlert();
        fixture.Alerts.Setup(x => x.FindOpenAsync(fixture.TenantId, fixture.EmployeeId, MissedDay, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(alert);

        var result = await fixture.Workflow.EnterMissedClockOutAsync(Missed(fixture), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        record.ActualEnd.Should().Be(On(17));
        record.WorkedMinutes.Should().Be(480);
        record.Status.Should().Be(AttendanceRecord.StatusClockedOut);
        alert.ResolvedByEmployeeId.Should().Be(fixture.ApproverEmployeeId);
        fixture.AddedCorrection.Should().BeEquivalentTo(new
        {
            fixture.EmployeeId, WorkDate = MissedDay, CorrectionType = AttendanceCorrection.TypeClockOut,
            Status = AttendanceCorrection.StatusApproved, RequestedById = fixture.ApproverUserId,
            ReviewedById = (Guid?)fixture.ApproverUserId, OriginalClockOutAt = (DateTimeOffset?)null
        });
        fixture.Notifications.Should().ContainSingle(x =>
            x.RecipientUserId == fixture.RequesterUserId && x.TemplateCode == "attendance_clock_out_entered");
    }

    [Fact]
    public async Task EnterMissedClockOut_EndsABreakThatWasNeverEndedAtTheClockOut()
    {
        var fixture = Fixture.ForMissedClockOut(out var record);
        fixture.Attendance.Setup(x => x.ListBreaksAsync(fixture.TenantId, fixture.EmployeeId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new BreakRecord { Id = Guid.NewGuid(), BreakStart = On(16, 30), BreakEnd = null }]);

        var result = await fixture.Workflow.EnterMissedClockOutAsync(Missed(fixture), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        record.BreakMinutes.Should().Be(30);
        record.WorkedMinutes.Should().Be(450);
        fixture.Attendance.Verify(x => x.AddBreakAsync(It.Is<BreakRecord>(b => b.BreakEnd == On(17)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("no permission", 403)]
    [InlineData("not covered", 403)]
    [InlineData("self", 403)]
    [InlineData("already clocked out", 409)]
    [InlineData("never clocked in", 409)]
    [InlineData("today", 409)]
    [InlineData("own request waiting", 409)]
    [InlineData("before clock in", 422)]
    [InlineData("next day", 422)]
    [InlineData("before the last break ended", 422)]
    public async Task EnterMissedClockOut_IsRefused(string reason, int status)
    {
        var fixture = Fixture.ForMissedClockOut(out var record);
        var command = Missed(fixture);
        switch (reason)
        {
            case "no permission":
                fixture.CurrentUser.Setup(x => x.HasPermission("attendance:approve")).Returns(false);
                break;
            case "not covered":
                fixture.Authority.Setup(x => x.ResolveVisibilityAsync(It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new EmployeeAuthorityVisibilityScope(fixture.ApproverUserId, fixture.LegalEntityId, false, []));
                break;
            case "self":
                command = command with { EmployeeId = fixture.ApproverEmployeeId };
                break;
            case "already clocked out":
                record.ActualEnd = On(16);
                break;
            case "never clocked in":
                record.ActualStart = null;
                break;
            case "today":
                fixture.Record.ActualStart = fixture.Now.AddHours(-1);
                command = command with { WorkDate = fixture.WorkDate, ClockOutAt = fixture.Now };
                break;
            case "own request waiting":
                fixture.Corrections.Setup(x => x.HasPendingForRecordAsync(fixture.TenantId, fixture.EmployeeId, record.Id, AttendanceCorrection.TypeFullDay, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(true);
                break;
            case "before clock in":
                command = command with { ClockOutAt = On(8) };
                break;
            case "next day":
                command = command with { ClockOutAt = On(9).AddDays(1) };
                break;
            case "before the last break ended":
                fixture.Attendance.Setup(x => x.ListBreaksAsync(fixture.TenantId, fixture.EmployeeId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
                    .ReturnsAsync([new BreakRecord { Id = Guid.NewGuid(), BreakStart = On(16, 30), BreakEnd = On(17, 30) }]);
                break;
        }

        var result = await fixture.Workflow.EnterMissedClockOutAsync(command, CancellationToken.None);

        result.StatusCode.Should().Be(status);
        fixture.AddedCorrection.Should().BeNull();
        fixture.Notifications.Should().BeEmpty();
        fixture.Corrections.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private sealed class Fixture
    {
        public readonly Guid TenantId = Guid.NewGuid();
        public readonly Guid RequesterUserId = Guid.NewGuid();
        public readonly Guid ApproverUserId = Guid.NewGuid();
        public readonly Guid EmployeeId = Guid.NewGuid();
        public readonly Guid ApproverEmployeeId = Guid.NewGuid();
        public readonly Guid LegalEntityId = Guid.NewGuid();
        public readonly Guid PositionId = Guid.NewGuid();
        public readonly DateOnly WorkDate = new(2026, 8, 24);
        public readonly DateTimeOffset Now = new(2026, 8, 24, 10, 0, 0, TimeSpan.Zero);

        public readonly Mock<ICurrentUser> CurrentUser = new();
        public readonly Mock<IDateTimeProvider> Clock = new();
        public readonly Mock<CoreEmployeeRepository> Employees = new();
        public readonly Mock<ILegalEntityRepository> LegalEntities = new();
        public readonly Mock<IClockInPolicyRepository> Policies = new();
        public readonly Mock<IAttendanceReadRepository> Attendance = new();
        public readonly Mock<IAttendanceCorrectionRepository> Corrections = new();
        public readonly Mock<IEmployeeAuthorityResolver> Authority = new();
        public readonly Mock<IPositionRepository> Positions = new();
        public readonly Mock<INotificationDispatcher> Dispatcher = new();
        public readonly Mock<ONEVO.Application.Features.Leave.Request.RepositoryInterfaces.ILeaveRequestReadRepository> Leave = new();
        public readonly FakeUnitOfWork UnitOfWork = new();
        public readonly FakeWorkScheduleProvider Schedules = FakeWorkScheduleProvider.None();
        public readonly List<NotificationCall> Notifications = [];
        public bool NotificationWasCreatedInsideTransaction { get; private set; }
        public Mock<ONEVO.Application.Features.Inbox.Services.IInboxChangeNotifier> Inbox { get; } = new();
        public Mock<ONEVO.Application.Features.TimeAttendance.Alerts.IAttendanceAlertRepository> Alerts { get; } = new();
        public List<string> Order { get; } = new();
        public List<Guid> InboxRecipients { get; } = new();
        public ONEVO.Application.Features.Conversations.Contracts.ItemRef? InboxItem { get; private set; }
        public readonly AttendanceRecord Record;
        public AttendanceCorrection? AddedCorrection { get; private set; }
        public AttendanceCorrectionWorkflow Workflow;

        public Fixture(bool approvalRequired, bool actingAsApprover = false, string? timezone = "UTC")
        {
            var actorUserId = actingAsApprover ? ApproverUserId : RequesterUserId;
            CurrentUser.SetupGet(x => x.IsAuthenticated).Returns(true);
            CurrentUser.SetupGet(x => x.UserId).Returns(actorUserId);
            CurrentUser.SetupGet(x => x.TenantId).Returns(TenantId);
            CurrentUser.Setup(x => x.HasPermission(It.IsAny<string>())).Returns(true);
            Clock.SetupGet(x => x.UtcNow).Returns(Now);
            Clock.SetupGet(x => x.Today).Returns(WorkDate);

            var employee = new Employee
            {
                Id = EmployeeId, TenantId = TenantId, UserId = RequesterUserId,
                LegalEntityId = LegalEntityId, FirstName = "Alex", LastName = "Employee"
            };
            var approverEmployee = new Employee
            {
                Id = ApproverEmployeeId, TenantId = TenantId, UserId = ApproverUserId,
                LegalEntityId = LegalEntityId, FirstName = "Sarah", LastName = "Approver"
            };
            var legalEntity = new LegalEntity
            {
                Id = LegalEntityId, TenantId = TenantId, Name = "Acme",
                Timezone = timezone, WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(17, 0),
                StandardWorkingDays = "[1,2,3,4,5]", BreakDurationMinutes = 60
            };
            Policy = new ClockInPolicy
            {
                Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId,
                ScopeType = ClockInPolicy.ScopeFullCompany, EffectiveFrom = WorkDate.AddDays(-10),
                CorrectionRequiresApproval = approvalRequired
            };
            Record = new AttendanceRecord
            {
                Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId, Date = WorkDate,
                ExpectedWorkingDay = true, ScheduledStart = new TimeOnly(9, 0), ScheduledEnd = new TimeOnly(17, 0),
                Status = AttendanceRecord.StatusNotClockedIn, CreatedAt = Now, UpdatedAt = Now
            };

            Employees.Setup(x => x.GetDefaultForUserAsync(TenantId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(employee);
            Employees.Setup(x => x.GetByIdAsync(TenantId, EmployeeId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(employee);
            Employees.Setup(x => x.GetByIdAsync(TenantId, ApproverEmployeeId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(approverEmployee);
            LegalEntities.Setup(x => x.GetByIdForTenantAsync(TenantId, LegalEntityId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(legalEntity);
            Policies.Setup(x => x.ListByLegalEntityAsync(TenantId, LegalEntityId, false, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new[] { Policy });
            Attendance.Setup(x => x.GetTrackedRecordAsync(TenantId, EmployeeId, WorkDate, It.IsAny<CancellationToken>()))
                .ReturnsAsync(Record);
            Attendance.Setup(x => x.ListBreaksAsync(TenantId, EmployeeId, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<BreakRecord>());
            Attendance.Setup(x => x.AddRecordAsync(It.IsAny<AttendanceRecord>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            Attendance.Setup(x => x.AddBreakAsync(It.IsAny<BreakRecord>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            Attendance.Setup(x => x.DeleteBreakAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            Corrections.Setup(x => x.HasPendingForRecordAsync(TenantId, EmployeeId, It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(false);
            Corrections.Setup(x => x.AddAsync(It.IsAny<AttendanceCorrection>(), It.IsAny<CancellationToken>()))
                .Callback<AttendanceCorrection, CancellationToken>((correction, _) => AddedCorrection = correction)
                .Returns(Task.CompletedTask);
            Corrections.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => Order.Add("save")).ReturnsAsync(1);
            Inbox.Setup(x => x.EnqueueAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<Guid>>(), It.IsAny<ONEVO.Application.Features.Conversations.Contracts.ItemRef>(), It.IsAny<CancellationToken>()))
                .Callback((Guid _, IEnumerable<Guid> ids, ONEVO.Application.Features.Conversations.Contracts.ItemRef item, CancellationToken _) => { Order.Add("inbox"); InboxRecipients.AddRange(ids); InboxItem = item; })
                .Returns(Task.CompletedTask);
            Leave.Setup(x => x.ListApprovedCoveringAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
            Leave.Setup(x => x.ListPartiallyCancelledCoveringAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync([]);
            Positions.Setup(x => x.GetByIdAsync(TenantId, PositionId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Position { Id = PositionId, TenantId = TenantId, LegalEntityId = LegalEntityId, Name = "HR Manager" });
            Authority.Setup(x => x.ResolveVisibilityAsync(
                    It.IsAny<EmployeeAuthorityVisibilityRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new EmployeeAuthorityVisibilityScope(
                    actorUserId, LegalEntityId, false, new[] { EmployeeId }));
            Authority.Setup(x => x.ResolveApproverAsync(
                    It.IsAny<EmployeeApprovalRouteRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Result<EmployeeApprovalRoute>.Success(new EmployeeApprovalRoute(
                    ApproverEmployeeId, ApproverUserId, PositionId, "attendance:approve",
                    EmployeeAuthorityPurpose.AttendanceCorrectionApproval,
                    EmployeeApprovalRouteSource.PositionCoverage, 1)));
            Dispatcher.Setup(x => x.SendTemplatedAsync(
                    It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                    It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<string?>(), It.IsAny<Guid?>(),
                    It.IsAny<CancellationToken>()))
                .Callback((Guid tenantId, Guid userId, string code, IReadOnlyDictionary<string, string> placeholders,
                    string? relatedType, Guid? relatedId, CancellationToken _) =>
                    {
                        NotificationWasCreatedInsideTransaction |= UnitOfWork.IsInTransaction;
                        Notifications.Add(new NotificationCall(tenantId, userId, code, relatedType, relatedId));
                    })
                .Returns(Task.CompletedTask);

            Workflow = new AttendanceCorrectionWorkflow(CurrentUser.Object, Clock.Object, Employees.Object,
                LegalEntities.Object, Policies.Object, Attendance.Object, Corrections.Object,
                Authority.Object, Positions.Object, Dispatcher.Object, UnitOfWork, Schedules,
                leaveRequests: Leave.Object, inbox: Inbox.Object, alerts: Alerts.Object);
        }

        /// <summary>The approver acts; Alex clocked in at 09:00 on Friday 21 August and never clocked out.</summary>
        public static Fixture ForMissedClockOut(out AttendanceRecord record)
        {
            var fixture = new Fixture(approvalRequired: true, actingAsApprover: true);
            fixture.Employees.Setup(x => x.GetDefaultForUserAsync(fixture.TenantId, fixture.ApproverUserId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new Employee
                {
                    Id = fixture.ApproverEmployeeId, TenantId = fixture.TenantId, UserId = fixture.ApproverUserId,
                    LegalEntityId = fixture.LegalEntityId, FirstName = "Sarah", LastName = "Approver"
                });
            record = new AttendanceRecord
            {
                Id = Guid.NewGuid(), TenantId = fixture.TenantId, EmployeeId = fixture.EmployeeId, Date = MissedDay,
                ExpectedWorkingDay = true, ActualStart = On(9), Status = AttendanceRecord.StatusActive
            };
            fixture.Attendance.Setup(x => x.GetTrackedRecordAsync(fixture.TenantId, fixture.EmployeeId, MissedDay, It.IsAny<CancellationToken>()))
                .ReturnsAsync(record);
            return fixture;
        }

        public ClockInPolicy Policy { get; }

        public ClockInPolicy CreatePolicy(bool approvalRequired) => new()
        {
            Id = Guid.NewGuid(), TenantId = TenantId, LegalEntityId = LegalEntityId,
            ScopeType = ClockInPolicy.ScopeFullCompany, EffectiveFrom = WorkDate.AddDays(-10),
            CorrectionRequiresApproval = approvalRequired
        };

        public RequestAttendanceCorrectionCommand Request() => new(
            WorkDate, AttendanceCorrection.TypeClockIn,
            new DateTimeOffset(2026, 8, 24, 9, 15, 0, TimeSpan.Zero), null, null,
            "Forgot to clock in.");

        public AttendanceCorrection PendingCorrection() => new()
        {
            Id = Guid.NewGuid(), TenantId = TenantId, EmployeeId = EmployeeId,
            LegalEntityId = LegalEntityId, AttendanceRecordId = Record.Id, WorkDate = WorkDate,
            CorrectionType = AttendanceCorrection.TypeClockIn,
            RequestedClockInAt = new DateTimeOffset(2026, 8, 24, 9, 15, 0, TimeSpan.Zero),
            OriginalBreakJson = "[]", RequestedById = RequesterUserId,
            Status = AttendanceCorrection.StatusPending, ApprovalRequired = true, Reason = "Forgot to clock in.",
            CreatedAt = Now, UpdatedAt = Now
        };
    }

    private sealed record NotificationCall(
        Guid TenantId, Guid RecipientUserId, string TemplateCode,
        string? RelatedEntityType, Guid? RelatedEntityId);
}
