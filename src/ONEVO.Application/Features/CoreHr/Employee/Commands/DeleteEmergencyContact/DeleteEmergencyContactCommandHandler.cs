using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;

namespace ONEVO.Application.Features.CoreHr.Employee.Commands.DeleteEmergencyContact;

public class DeleteEmergencyContactCommandHandler : IRequestHandler<DeleteEmergencyContactCommand, Result>
{
    private readonly Common.RepositoryInterfaces.IEmployeeRepository _commonEmployees;
    private readonly IEmployeeProfileRepository _profile;
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeProfileEditGuard? _editGuard;

    public DeleteEmergencyContactCommandHandler(
        Common.RepositoryInterfaces.IEmployeeRepository commonEmployees, IEmployeeProfileRepository profile, ICurrentUser currentUser,
        IEmployeeProfileEditGuard? editGuard = null)
    {
        _commonEmployees = commonEmployees;
        _profile = profile;
        _currentUser = currentUser;
        _editGuard = editGuard;
    }

    public async Task<Result> Handle(DeleteEmergencyContactCommand request, CancellationToken ct)
    {
        var (employeeId, error) = await EmployeeProfileEditTarget.ResolveAsync(
            request.EmployeeId, _currentUser, _commonEmployees, _editGuard, ct);
        if (error is not null)
            return error;

        var tenantId = _currentUser.TenantId;
        var contact = await _profile.GetEmergencyContactAsync(tenantId, employeeId, request.ContactId, ct);
        if (contact is null)
            return Result.NotFound("Emergency contact not found.");

        _profile.RemoveEmergencyContact(contact);
        await _profile.SaveChangesAsync(ct);
        return Result.Success();
    }
}
