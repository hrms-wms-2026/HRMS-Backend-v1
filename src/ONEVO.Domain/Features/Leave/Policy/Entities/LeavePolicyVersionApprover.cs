using ONEVO.Domain.Common;

namespace ONEVO.Domain.Features.Leave.Policy.Entities;

/// <summary>One approver step of a policy version. A version without rows sends requests to the employee's usual
/// approver, as every policy did before steps existed.</summary>
public class LeavePolicyVersionApprover : ITenantOwnedEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid LeavePolicyVersionId { get; set; }
    public int SequenceOrder { get; set; }
    public string Kind { get; set; } = Common.LeavePolicyApproverKinds.Usual;
    /// <summary>The named person; null for the usual approver.</summary>
    public Guid? EmployeeId { get; set; }
}
