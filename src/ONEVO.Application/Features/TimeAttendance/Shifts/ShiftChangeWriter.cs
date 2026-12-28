using ONEVO.Domain.Common;
using System.Globalization;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.TimeAttendance.Schedules;
using ONEVO.Domain.Features.TimeAttendance.Entities;

namespace ONEVO.Application.Features.TimeAttendance.Shifts;

/// <summary>What every schedule change shares: one transaction, one change at a time per company, a history line and the
/// employee's notification.</summary>
public sealed class ShiftChangeWriter(
    ICurrentUser currentUser, IUnitOfWork unitOfWork, IShiftRepository shifts, INotificationDispatcher notifications,
    IDateTimeProvider clock)
{
    /// <summary>Runs <paramref name="change"/> while no other schedule change of this company can run. It must load what
    /// it changes itself: it can run again after a lost connection, and earlier reads may be out of date.</summary>
    public Task<T> RunAsync<T>(Guid legalEntityId, Func<CancellationToken, Task<T>> change, CancellationToken ct) =>
        unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            unitOfWork.ClearTracking();
            await shifts.LockAsync(legalEntityId, token);
            return await change(token);
        }, ct);

    public void AddHistory(
        Guid employeeId, string kind, string before, string after, DateOnly from, DateOnly? to, string? details = null) =>
        shifts.Add(new ShiftAssignmentChange
        {
            Id = SequentialGuid.NewId(),
            TenantId = currentUser.TenantId,
            EmployeeId = employeeId,
            Kind = kind,
            Before = Cut(before, 200),
            After = Cut(after, 200),
            StartsOn = from,
            EndsOn = to,
            Details = details is null ? null : Cut(details, 300),
            ChangedByUserId = currentUser.UserId,
            ChangedAt = clock.UtcNow,
        });

    /// <summary>Stages the bell notification; it is saved together with the change.</summary>
    public Task NotifyAsync(ShiftPerson person, DateOnly from, string schedule, CancellationToken ct) =>
        // An employee who never got a user account has no bell.
        person.UserId == Guid.Empty
            ? Task.CompletedTask
            : notifications.SendTemplatedAsync(
                currentUser.TenantId, person.UserId, EmployeeWorkScheduleTarget.NotificationTemplate,
                new Dictionary<string, string>
                {
                    ["effectiveFrom"] = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["schedule"] = schedule,
                },
                EmployeeWorkScheduleTarget.RelatedEntityType, person.Id, ct);

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
