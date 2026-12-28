using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.TimeAttendance.Shifts;
using CommonEmployees = ONEVO.Application.Common.RepositoryInterfaces.IEmployeeRepository;

namespace ONEVO.Application.Features.TimeAttendance.Schedules.Commands.DeleteEmployeeWorkSchedule;

public sealed class DeleteEmployeeWorkScheduleCommandHandler(
    ICurrentUser currentUser,
    IEmployeeWorkScheduleAccess access,
    CommonEmployees employees,
    ILegalEntityRepository legalEntities,
    IEmployeeWorkScheduleRepository schedules,
    IDateTimeProvider clock,
    EmployeeWorkScheduleChangeLog? changeLog = null) : IRequestHandler<DeleteEmployeeWorkScheduleCommand, Result<Unit>>
{
    public async Task<Result<Unit>> Handle(DeleteEmployeeWorkScheduleCommand request, CancellationToken ct)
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

    private async Task<Result<Unit>> ApplyAsync(DeleteEmployeeWorkScheduleCommand request, EmployeeWorkScheduleTarget target, CancellationToken ct)
    {
        var tenantId = currentUser.TenantId;
        var row = await schedules.GetByIdAsync(tenantId, request.EmployeeId, request.VersionId, ct);
        if (row is null)
            return Result<Unit>.NotFound(EmployeeWorkScheduleTarget.VersionNotFound);

        if (row.EffectiveFrom < target.Today)
            return Result<Unit>.Failure(EmployeeWorkScheduleTarget.AlreadyStartedDelete);

        schedules.Remove(row);
        if (changeLog is not null)
            await changeLog.RecordAsync(row.EmployeeId, target.LegalEntity, row.EffectiveFrom, row.Id, null, ct);
        await schedules.SaveChangesAsync(ct);
        return Result<Unit>.Success(Unit.Value);
    }
}
