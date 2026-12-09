using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;
using IUnitOfWork = ONEVO.Application.Common.RepositoryInterfaces.IUnitOfWork;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.UpdateEmployeeWorkSchedule;

public sealed class UpdateEmployeeWorkScheduleCommandHandler(
    ICurrentUser currentUser,
    IEmployeeWorkScheduleAccess access,
    CommonEmployees employees,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleRepository schedules,
    IUnitOfWork unitOfWork,
    INotificationDispatcher notifications,
    IDateTimeProvider clock) : IRequestHandler<UpdateEmployeeWorkScheduleCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(UpdateEmployeeWorkScheduleCommand request, CancellationToken ct)
    {
        if (!await access.CanEditAsync(request.EmployeeId, ct))
            return Result<Unit>.Forbidden();

        var tenantId = currentUser.TenantId;
        var now = clock.UtcNow;
        var loaded = await EmployeeWorkScheduleTarget.LoadAsync(employees, legalEntities, now, tenantId, request.EmployeeId, ct);
        if (!loaded.IsSuccess)
            return Result<Unit>.Failure(loaded.Error!, loaded.StatusCode ?? 400);
        var target = loaded.Value!;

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
        await unitOfWork.SaveChangesAsync(ct);

        if (target.Employee.UserId != Guid.Empty)
            await notifications.SendTemplatedAsync(
                tenantId, target.Employee.UserId, EmployeeWorkScheduleTarget.NotificationTemplate,
                EmployeeWorkScheduleTarget.Placeholders(row), EmployeeWorkScheduleTarget.RelatedEntityType, row.Id, ct);

        return Result<Unit>.Success(Unit.Value);
    }
}
