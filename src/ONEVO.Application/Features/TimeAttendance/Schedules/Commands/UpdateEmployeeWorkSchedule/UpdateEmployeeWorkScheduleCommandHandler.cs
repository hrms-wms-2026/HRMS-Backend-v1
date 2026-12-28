using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.UpdateEmployeeWorkSchedule;

public sealed class UpdateEmployeeWorkScheduleCommandHandler(
    ICurrentUser currentUser,
    IEmployeeWorkScheduleAccess access,
    CommonEmployees employees,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleRepository schedules,
    INotificationDispatcher notifications,
    IDateTimeProvider clock,
    EmployeeWorkScheduleChangeLog? changeLog = null) : IRequestHandler<UpdateEmployeeWorkScheduleCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(UpdateEmployeeWorkScheduleCommand request, CancellationToken ct)
    {
        if (!await access.CanEditAsync(request.EmployeeId, ct))
            return Result<Unit>.Forbidden();

        var tenantId = currentUser.TenantId;
        var loaded = await EmployeeWorkScheduleTarget.LoadAsync(employees, legalEntities, clock.UtcNow, tenantId, request.EmployeeId, ct);
        if (!loaded.IsSuccess)
            return Result<Unit>.Failure(loaded.Error!, loaded.StatusCode ?? 400);
        var target = loaded.Value!;

        return changeLog is null
            ? await ApplyAsync(request, target, ct)
            : await changeLog.RunAsync(target.LegalEntity.Id, token => ApplyAsync(request, target, token), ct);
    }

    private async Task<Result<Unit>> ApplyAsync(UpdateEmployeeWorkScheduleCommand request, EmployeeWorkScheduleTarget target, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var row = await schedules.GetByIdAsync(tenantId, request.EmployeeId, request.VersionId, ct);
        if (row is null)
            return Result<Unit>.NotFound(EmployeeWorkScheduleTarget.VersionNotFound);

        // A change that started before today already shaped past days (alerts, deductions); it stays as is.
        if (row.EffectiveFrom < target.Today)
            return Result<Unit>.Failure(EmployeeWorkScheduleTarget.AlreadyStartedEdit);

        if (request.EffectiveFrom < target.Today)
            return Result<Unit>.Failure(EmployeeWorkScheduleTarget.StartDateInPast);

        if (await schedules.ExistsOnDateAsync(tenantId, request.EmployeeId, request.EffectiveFrom, row.Id, ct))
            return Result<Unit>.Conflict(EmployeeWorkScheduleTarget.DuplicateDate);

        EmployeeWorkScheduleTarget.Apply(row, request);
        row.UpdatedAt = now;
        if (changeLog is not null)
            await changeLog.RecordAsync(row.EmployeeId, target.LegalEntity, row.EffectiveFrom, row.Id, row, ct);

        // Staged before the save so the edit and its bell notification commit together.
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
            return Result<Unit>.Conflict(EmployeeWorkScheduleTarget.DuplicateDate);
        }

        return Result<Unit>.Success(Unit.Value);
    }
}
