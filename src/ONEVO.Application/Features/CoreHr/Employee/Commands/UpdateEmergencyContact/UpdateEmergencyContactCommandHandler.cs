using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;

namespace ONEVO.Application.Features.CoreHr.Employee.Commands.UpdateEmergencyContact;

public class UpdateEmergencyContactCommandHandler : IRequestHandler<UpdateEmergencyContactCommand, Result>
{
    private readonly Common.RepositoryInterfaces.IEmployeeRepository _commonEmployees;
    private readonly IEmployeeProfileRepository _profile;
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeProfileEditGuard? _editGuard;

    public UpdateEmergencyContactCommandHandler(
        Common.RepositoryInterfaces.IEmployeeRepository commonEmployees, IEmployeeProfileRepository profile, ICurrentUser currentUser,
        IEmployeeProfileEditGuard? editGuard = null)
    {
        _commonEmployees = commonEmployees;
        _profile = profile;
        _currentUser = currentUser;
        _editGuard = editGuard;
    }

    public async Task<Result> Handle(UpdateEmergencyContactCommand request, CancellationToken ct)
    {
        var (employeeId, error) = await EmployeeProfileEditTarget.ResolveAsync(
            request.EmployeeId, _currentUser, _commonEmployees, _editGuard, ct);
        if (error is not null)
            return error;

        var tenantId = _currentUser.TenantId;
        var contact = await _profile.GetEmergencyContactAsync(tenantId, employeeId, request.ContactId, ct);
        if (contact is null)
            return Result.NotFound("Emergency contact not found.");

        contact.Name = request.Name.Trim();
        contact.Relationship = request.Relationship.Trim();
        contact.Phone = request.Phone.Trim();
        contact.Email = request.Email?.Trim();
        contact.IsPrimary = request.IsPrimary;
        contact.UpdatedAt = DateTimeOffset.UtcNow;

        await _profile.SaveChangesAsync(ct);
        return Result.Success();
    }
}
