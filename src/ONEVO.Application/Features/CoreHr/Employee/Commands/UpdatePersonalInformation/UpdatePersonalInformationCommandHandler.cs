using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.CoreHr.Employee.Commands.UpdatePersonalInformation;

public class UpdatePersonalInformationCommandHandler : IRequestHandler<UpdatePersonalInformationCommand, Result>
{
    private readonly Common.RepositoryInterfaces.IEmployeeRepository _commonEmployees;
    private readonly IEmployeeRepository _featureEmployees;
    private readonly IEmployeeProfileRepository _profile;
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeProfileEditGuard? _editGuard;

    public UpdatePersonalInformationCommandHandler(
        Common.RepositoryInterfaces.IEmployeeRepository commonEmployees,
        IEmployeeRepository featureEmployees,
        IEmployeeProfileRepository profile,
        ICurrentUser currentUser,
        IEmployeeProfileEditGuard? editGuard = null)
    {
        _commonEmployees = commonEmployees;
        _featureEmployees = featureEmployees;
        _profile = profile;
        _currentUser = currentUser;
        _editGuard = editGuard;
    }

    public async Task<Result> Handle(UpdatePersonalInformationCommand request, CancellationToken ct)
    {
        var (employeeId, error) = await EmployeeProfileEditTarget.ResolveAsync(
            request.EmployeeId, _currentUser, _commonEmployees, _editGuard, ct);
        if (error is not null)
            return error;

        var tenantId = _currentUser.TenantId;
        var tracked = await _featureEmployees.GetTrackedByIdAsync(tenantId, employeeId, ct);
        if (tracked is null)
            return Result.NotFound(request.EmployeeId is null
                ? "No employee record for the current user."
                : "The employee could not be found.");

        tracked.FirstName = request.FirstName.Trim();
        tracked.LastName = request.LastName.Trim();
        tracked.Phone = request.Phone?.Trim();
        tracked.DateOfBirth = request.DateOfBirth;
        tracked.Gender = request.Gender;
        tracked.NationalityId = request.NationalityId;
        tracked.DisplayTimezone = request.DisplayTimezone;
        tracked.UpdatedAt = DateTimeOffset.UtcNow;

        _featureEmployees.SetExpectedVersion(tracked, request.Version);

        _profile.ReplaceAddresses(tenantId, tracked.Id, request.Addresses
            .Select(a => new EmployeeAddress
            {
                Id = SequentialGuid.NewId(),
                TenantId = tenantId,
                EmployeeId = tracked.Id,
                AddressType = a.AddressType,
                AddressJson = a.AddressJson,
                IsPrimary = a.IsPrimary,
                CreatedById = _currentUser.UserId,
                CreatedAt = DateTimeOffset.UtcNow
            }).ToList());

        try
        {
            await _profile.SaveChangesAsync(ct);
        }
        catch (ConcurrencyConflictException)
        {
            return Result.Conflict("This profile was just updated elsewhere. Please refresh and try again.");
        }

        return Result.Success();
    }
}
