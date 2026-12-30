using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Auth.Login.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.Helpers;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.ServiceInterfaces;
using ONEVO.Domain.Features.Auth.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.CoreHr.Employee.Commands.UpdateBankDetails;

public class UpdateBankDetailsCommandHandler : IRequestHandler<UpdateBankDetailsCommand, Result>
{
    private readonly Common.RepositoryInterfaces.IEmployeeRepository _commonEmployees;
    private readonly IEmployeeProfileRepository _profile;
    private readonly IEncryptionService _encryption;
    private readonly ICurrentUser _currentUser;
    private readonly IEmployeeProfileEditGuard? _editGuard;
    private readonly IAuditLogRepository? _auditLogs;

    public UpdateBankDetailsCommandHandler(
        Common.RepositoryInterfaces.IEmployeeRepository commonEmployees,
        IEmployeeProfileRepository profile,
        IEncryptionService encryption,
        ICurrentUser currentUser,
        IEmployeeProfileEditGuard? editGuard = null,
        IAuditLogRepository? auditLogs = null)
    {
        _commonEmployees = commonEmployees;
        _profile = profile;
        _encryption = encryption;
        _currentUser = currentUser;
        _editGuard = editGuard;
        _auditLogs = auditLogs;
    }

    public async Task<Result> Handle(UpdateBankDetailsCommand request, CancellationToken ct)
    {
        // Permission check is redundant with the controller's [RequirePermission("employees:write")]
        // but kept here too - handlers must not rely solely on controller attributes (backend-arch
        // §3.4: permission decisions are made server-side, and a handler can be invoked by other
        // future callers that skip the controller's attribute).
        if (!_currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");
        if (!_currentUser.HasPermission(PermissionCatalog.Employees.Write))
            return Result.Forbidden("You do not have permission to edit payroll details.");
        // Editing someone else's bank details also needs employees:read:sensitive - the permission
        // that shows the full current numbers - so an editor is never overwriting them blind.
        if (request.EmployeeId is not null && !_currentUser.HasPermission(PermissionCatalog.Employees.ReadSensitive))
            return Result.Forbidden("You do not have permission to edit this employee's bank details.");

        // An HR bank edit is the payroll-redirection risk, so it is always audited (like a reveal).
        if (request.EmployeeId is not null && _auditLogs is null)
            return Result.Forbidden("You do not have permission to edit this employee's bank details.");

        var (employeeId, error) = await EmployeeProfileEditTarget.ResolveAsync(
            request.EmployeeId, _currentUser, _commonEmployees, _editGuard, ct);
        if (error is not null)
            return error;

        var tenantId = _currentUser.TenantId;
        var existing = await _profile.GetPrimaryBankDetailAsync(tenantId, employeeId, ct);
        var encryptedAccountNumber = _encryption.Encrypt(request.AccountNumber);

        if (existing is not null)
        {
            existing.BankName = request.BankName.Trim();
            existing.BranchName = request.BranchName.Trim();
            existing.AccountHolderName = request.AccountHolderName.Trim();
            existing.AccountNumberEncrypted = encryptedAccountNumber;
            existing.AccountType = request.AccountType.Trim();
            existing.RoutingNumber = request.RoutingNumber?.Trim();
            existing.UpdatedAt = DateTimeOffset.UtcNow;
        }
        else
        {
            await _profile.AddBankDetailAsync(new EmployeeBankDetail
            {
                Id = SequentialGuid.NewId(),
                TenantId = tenantId,
                EmployeeId = employeeId,
                BankName = request.BankName.Trim(),
                BranchName = request.BranchName.Trim(),
                AccountHolderName = request.AccountHolderName.Trim(),
                AccountNumberEncrypted = encryptedAccountNumber,
                AccountType = request.AccountType.Trim(),
                RoutingNumber = request.RoutingNumber?.Trim(),
                IsPrimary = true,
                CreatedById = _currentUser.UserId,
                CreatedAt = DateTimeOffset.UtcNow
            }, ct);
        }

        if (request.EmployeeId is not null)
        {
            // No account numbers in the entry: who changed whose bank details, and when.
            await _auditLogs!.AddAsync(new AuditLog
            {
                Id = SequentialGuid.NewId(),
                TenantId = tenantId,
                UserId = _currentUser.UserId,
                Action = "employee.bank_details_updated",
                ResourceType = "Employee",
                ResourceId = employeeId,
                CreatedAt = DateTimeOffset.UtcNow
            }, ct);
        }

        await _profile.SaveChangesAsync(ct);
        return Result.Success();
    }
}
