using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;
using IUnitOfWork = ONEVO.Application.Common.RepositoryInterfaces.IUnitOfWork;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.DeleteEmployeeWorkSchedule;

public sealed class DeleteEmployeeWorkScheduleCommandHandler(
    ICurrentUser currentUser,
    IEmployeeWorkScheduleAccess access,
    CommonEmployees employees,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleRepository schedules,
    IUnitOfWork unitOfWork,
    IDateTimeProvider clock) : IRequestHandler<DeleteEmployeeWorkScheduleCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(DeleteEmployeeWorkScheduleCommand request, CancellationToken ct)
    {
        if (!await access.CanEditAsync(request.EmployeeId, ct))
            return Result<Unit>.Forbidden();

        var tenantId = currentUser.TenantId;
        var loaded = await EmployeeWorkScheduleTarget.LoadAsync(employees, legalEntities, clock.UtcNow, tenantId, request.EmployeeId, ct);
        if (!loaded.IsSuccess)
            return Result<Unit>.Failure(loaded.Error!, loaded.StatusCode ?? 400);

        var row = await schedules.GetByIdAsync(tenantId, request.EmployeeId, request.VersionId, ct);
        if (row is null)
            return Result<Unit>.NotFound(EmployeeWorkScheduleTarget.VersionNotFound);

        if (row.EffectiveFrom < loaded.Value!.Today)
            return Result<Unit>.Failure(EmployeeWorkScheduleTarget.AlreadyStartedDelete);

        schedules.Remove(row);
        await unitOfWork.SaveChangesAsync(ct);
        return Result<Unit>.Success(Unit.Value);
    }
}
