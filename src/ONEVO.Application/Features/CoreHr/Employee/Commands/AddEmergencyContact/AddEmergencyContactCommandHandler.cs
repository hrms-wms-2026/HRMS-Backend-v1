using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.CoreHr.Employee.Commands.AddEmergencyContact;

public class AddEmergencyContactCommandHandler : IRequestHandler<AddEmergencyContactCommand, Result<Guid>>
{
    private readonly Common.RepositoryInterfaces.IEmployeeRepository _commonEmployees;
    private readonly IEmployeeProfileRepository _profile;
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeProfileEditGuard? _editGuard;

    public AddEmergencyContactCommandHandler(
        Common.RepositoryInterfaces.IEmployeeRepository commonEmployees, IEmployeeProfileRepository profile, ICurrentUser currentUser,
        IEmployeeProfileEditGuard? editGuard = null)
    {
        _commonEmployees = commonEmployees;
        _profile = profile;
        _currentUser = currentUser;
        _editGuard = editGuard;
    }

    public async Task<Result<Guid>> Handle(AddEmergencyContactCommand request, CancellationToken ct)
    {
        var (employeeId, error) = await EmployeeProfileEditTarget.ResolveAsync(
            request.EmployeeId, _currentUser, _commonEmployees, _editGuard, ct);
        if (error is not null)
            return Result<Guid>.Failure(error.Error!, error.StatusCode ?? 403);

        var tenantId = _currentUser.TenantId;
        var contact = new EmployeeEmergencyContact
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            EmployeeId = employeeId,
            Name = request.Name.Trim(),
            Relationship = request.Relationship.Trim(),
            Phone = request.Phone.Trim(),
            Email = request.Email?.Trim(),
            IsPrimary = request.IsPrimary,
            CreatedById = _currentUser.UserId,
            CreatedAt = DateTimeOffset.UtcNow
        };

        await _profile.AddEmergencyContactAsync(contact, ct);
        await _profile.SaveChangesAsync(ct);

        return Result<Guid>.Success(contact.Id);
    }
}
