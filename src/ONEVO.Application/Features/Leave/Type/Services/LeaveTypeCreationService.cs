using ONEVO.Application.Common.Helpers;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Type.Commands.CreateLeaveType;
using ONEVO.Application.Features.Leave.Type.DTOs.Responses;
using ONEVO.Application.Features.Leave.Type.Mappers;
using ONEVO.Application.Features.Leave.Type.RepositoryInterfaces;
using LeaveTypeEntity = ONEVO.Domain.Features.Leave.Type.Entities.LeaveType;
using ONEVO.Domain.Common;

namespace ONEVO.Application.Features.Leave.Type.Services;

/// <summary>The one place a leave type is created, for an explicit tenant. Used by the tenant
/// create command and by the platform's time-off configuration template.</summary>
public sealed class LeaveTypeCreationService
{
    private readonly ILeaveTypeRepository _leaveTypes;
    private readonly IDateTimeProvider _clock;

    public LeaveTypeCreationService(ILeaveTypeRepository leaveTypes, IDateTimeProvider clock)
    {
        _leaveTypes = leaveTypes;
        _clock = clock;
    }

    /// <summary>Creates and saves the leave type. Returns 409 when the name or code is taken.
    /// The request must already have passed <see cref="CreateLeaveTypeCommandValidator"/>.</summary>
    public async Task<Result<LeaveTypeResponse>> CreateAsync(Guid tenantId, CreateLeaveTypeCommand request, CancellationToken ct)
    {
        var name = request.Name.Trim();
        var code = NormalizeCode(request.Code);

        if (await _leaveTypes.ExistsByNameAsync(tenantId, name, excludingLeaveTypeId: null, ct))
            return Result<LeaveTypeResponse>.Conflict("A time off type with this name already exists.");

        if (await _leaveTypes.ExistsByCodeAsync(tenantId, code, excludingLeaveTypeId: null, ct))
            return Result<LeaveTypeResponse>.Conflict("A time off type with this code already exists.");

        var entity = new LeaveTypeEntity
        {
            Id = SequentialGuid.NewId(),
            TenantId = tenantId,
            Name = name,
            Code = code,
            Description = request.Description?.Trim(),
            Color = request.Color.Trim().ToUpperInvariant(),
            Icon = EntityIconRules.Normalize(request.Icon),
            IsPaid = request.IsPaid,
            ApplicableGender = request.ApplicableGender,
            RequiresDocument = request.RequiresDocument,
            DocumentRequiredAfterHours = request.RequiresDocument ? request.DocumentRequiredAfterHours : null,
            AcceptedDocumentTypes = request.AcceptedDocumentTypes ?? [],
            IsActive = true,
            CreatedAt = _clock.UtcNow
        };

        await _leaveTypes.AddAsync(entity, ct);
        await _leaveTypes.SaveChangesAsync(ct);

        return Result<LeaveTypeResponse>.Success(LeaveTypeMapper.ToResponse(entity));
    }

    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();
}
