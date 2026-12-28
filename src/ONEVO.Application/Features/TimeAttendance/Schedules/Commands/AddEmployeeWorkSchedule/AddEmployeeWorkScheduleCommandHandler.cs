using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using ONEVO.Domain.Features.TimeAttendance.Entities;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.AddEmployeeWorkSchedule;

public sealed class AddEmployeeWorkScheduleCommandHandler(
    ICurrentUser currentUser,
    IEmployeeWorkScheduleAccess access,
    CommonEmployees employees,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleRepository schedules,
    INotificationDispatcher notifications,
    IDateTimeProvider clock,
    EmployeeWorkScheduleChangeLog? changeLog = null) : IRequestHandler<AddEmployeeWorkScheduleCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(AddEmployeeWorkScheduleCommand request, CancellationToken ct)
    {
        if (!await access.CanEditAsync(request.EmployeeId, ct))
            return Result<Guid>.Forbidden();

        var tenantId = currentUser.TenantId;
        var loaded = await EmployeeWorkScheduleTarget.LoadAsync(employees, legalEntities, clock.UtcNow, tenantId, request.EmployeeId, ct);
        if (!loaded.IsSuccess)
            return Result<Guid>.Failure(loaded.Error!, loaded.StatusCode ?? 400);
        var target = loaded.Value!;

        if (request.EffectiveFrom < target.Today)
            return Result<Guid>.Failure(EmployeeWorkScheduleTarget.StartDateInPast);

        return changeLog is null
            ? await ApplyAsync(request, target, ct)
            : await changeLog.RunAsync(target.LegalEntity.Id, token => ApplyAsync(request, target, token), ct);
    }

    private async Task<Result<Guid>> ApplyAsync(AddEmployeeWorkScheduleCommand request, EmployeeWorkScheduleTarget target, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        if (await schedules.ExistsOnDateAsync(tenantId, request.EmployeeId, request.EffectiveFrom, null, ct))
            return Result<Guid>.Conflict(EmployeeWorkScheduleTarget.DuplicateDate);

        var row = new EmployeeWorkSchedule
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            EmployeeId = request.EmployeeId,
            CreatedByUserId = currentUser.UserId,
            CreatedAt = now,
        };
        EmployeeWorkScheduleTarget.Apply(row, request);

        schedules.Add(row);
        if (changeLog is not null)
            await changeLog.RecordAsync(row.EmployeeId, target.LegalEntity, row.EffectiveFrom, row.Id, row, ct);

        // The dispatcher only stages the bell rows; send before the save so the change and its
        // notification commit together. An employee who never got a user account has no bell.
        if (target.Employee.UserId != Guid.Empty)
            await notifications.SendTemplatedAsync(
                tenantId, target.Employee.UserId, EmployeeWorkScheduleTarget.NotificationTemplate,
                EmployeeWorkScheduleTarget.Placeholders(row), EmployeeWorkScheduleTarget.RelatedEntityType, row.Id, ct);

        try
        {
            await schedules.SaveChangesAsync(ct);
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<Guid>.Conflict(EmployeeWorkScheduleTarget.DuplicateDate);
        }

        return Result<Guid>.Success(row.Id);
    }
}
