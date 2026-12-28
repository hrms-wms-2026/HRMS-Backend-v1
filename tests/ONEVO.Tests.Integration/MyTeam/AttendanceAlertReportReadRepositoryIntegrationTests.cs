using FluentAssertions;
using ONEVO.Domain.Features.OrgStructure.Entities;
using ONEVO.Domain.Features.TimeAttendance.Alerts;
using ONEVO.Infrastructure.Persistence.Repositories.TimeAttendance;
using Xunit;

namespace ONEVO.Tests.Integration.MyTeam;

/// <summary>Runs the Attendance alerts report's read on SQL Server, so its joins are known to translate, and checks the
/// legal-entity, employee, date and soft-delete cuts.</summary>
public sealed class AttendanceAlertReportReadRepositoryIntegrationTests
{
    [Fact]
    public async Task Reads_alerts_with_deduction_leave_type_and_reviewer_for_the_range()
    {
        var helper = await MyTeamDb.CreateAsync();
        var day = new DateOnly(2026, 12, 10);

        Guid ann, reviewerId, charged, open;
        string reviewerName;
        await using (var db = helper.NewContext())
        {
            var annEmployee = helper.AddEmployee(db);
            ann = annEmployee.Id;
            var reviewer = helper.AddEmployee(db, lastName: "Reviewer");
            reviewerId = reviewer.Id;
            reviewerName = $"{reviewer.FirstName} {reviewer.LastName}";
            var outsider = helper.AddEmployee(db).Id;
            var otherEntity = new LegalEntity
            {
                Id = Guid.NewGuid(), TenantId = helper.TenantId, Name = "Other Co",
                Timezone = "UTC", WorkStartTime = new TimeOnly(9, 0), WorkEndTime = new TimeOnly(17, 0),
                StandardWorkingDays = "[1,2,3,4,5]", BreakDurationMinutes = 60,
            };
            db.LegalEntities.Add(otherEntity);
            var leaveTypeId = helper.AddLeaveType(db);

            AttendanceAlert Alert(Guid employee, string signal, DateOnly workDate, Guid? legalEntity = null,
                string status = AttendanceAlertStatuses.Open)
            {
                var alert = new AttendanceAlert
                {
                    Id = Guid.NewGuid(), TenantId = helper.TenantId, EmployeeId = employee,
                    LegalEntityId = legalEntity ?? helper.LegalEntityId, WorkDate = workDate, SignalKey = signal,
                    Status = status, DetectedAt = new DateTimeOffset(2026, 12, 10, 20, 0, 0, TimeSpan.Zero),
                };
                db.AttendanceAlerts.Add(alert);
                return alert;
            }

            var chargedAlert = Alert(ann, AttendanceAlertSignals.LateClockIns, day, status: AttendanceAlertStatuses.Resolved);
            chargedAlert.Outcome = AttendanceAlertOutcomes.Confirmed;
            chargedAlert.Note = "Third time";
            chargedAlert.ResolvedByEmployeeId = reviewerId;
            chargedAlert.ResolvedAt = new DateTimeOffset(2026, 12, 11, 6, 0, 0, TimeSpan.Zero);
            charged = chargedAlert.Id;
            db.AttendanceAlertDeductions.Add(new AttendanceAlertDeduction
            {
                Id = Guid.NewGuid(), TenantId = helper.TenantId, EmployeeId = ann, AlertId = charged,
                LeaveTypeId = leaveTypeId, Year = 2026, Minutes = 30, Multiplier = 1m, Hours = 0.5m,
                Status = AttendanceAlertDeductionStatuses.Charged,
            });

            open = Alert(ann, AttendanceAlertSignals.MissingClockOuts, day).Id;
            var noEntity = Alert(ann, AttendanceAlertSignals.ShortHoursDays, day);
            noEntity.LegalEntityId = null;
            Alert(ann, AttendanceAlertSignals.AbsentDays, day.AddDays(30));                    // outside the range
            Alert(ann, AttendanceAlertSignals.EarlyClockOuts, day, otherEntity.Id);             // other legal entity
            Alert(outsider, AttendanceAlertSignals.LateClockIns, day);                          // not asked for
            Alert(ann, AttendanceAlertSignals.IdleActivityAlerts, day).IsDeleted = true;        // soft-deleted
            await db.SaveChangesAsync();
        }

        await using var read = helper.NewContext();
        var items = await new EfAttendanceAlertReportReadRepository(read).ListAsync(
            helper.TenantId, helper.LegalEntityId, [ann], new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14));

        items.Select(i => i.SignalKey).Should().BeEquivalentTo(
            AttendanceAlertSignals.LateClockIns, AttendanceAlertSignals.MissingClockOuts, AttendanceAlertSignals.ShortHoursDays);

        var withDeduction = items.Single(i => i.Id == charged);
        withDeduction.Outcome.Should().Be(AttendanceAlertOutcomes.Confirmed);
        withDeduction.Note.Should().Be("Third time");
        withDeduction.ResolvedBy.Should().Be(reviewerName);
        withDeduction.ResolvedAt.Should().Be(new DateTimeOffset(2026, 12, 11, 6, 0, 0, TimeSpan.Zero));
        (withDeduction.DeductionHours, withDeduction.DeductionStatus).Should().Be((0.5m, AttendanceAlertDeductionStatuses.Charged));
        withDeduction.DeductionLeaveType.Should().NotBeNullOrEmpty();

        var plain = items.Single(i => i.Id == open);
        plain.Status.Should().Be(AttendanceAlertStatuses.Open);
        (plain.ResolvedBy, plain.DeductionHours, plain.DeductionLeaveType).Should().Be((null, null, null));
        plain.WorkDate.Should().Be(day);
    }
}
