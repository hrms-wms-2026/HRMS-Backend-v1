using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.Leave.Request.Entities;

/// <summary>Someone who was told that an approved request means its owner is away. Kept so the same people hear about a
/// change, and so the owner can see who was told.</summary>
public class LeaveRequestInformedPerson : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LeaveRequestId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid InformedByEmployeeId { get; set; }
    public DateTimeOffset InformedAt { get; set; } = DateTimeOffset.UtcNow;
}
