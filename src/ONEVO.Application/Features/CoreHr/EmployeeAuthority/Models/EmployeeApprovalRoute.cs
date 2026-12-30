namespace ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;

/// <summary>Successful result of IEmployeeAuthorityResolver.ResolveApproverAsync.
/// OwnerOrder is the coverage record's owner level (1=Primary, 2=Backup1, ...) when Source is
/// PositionCoverage or DepartmentCoverage, and null when Source is ReportingLine.</summary>
public sealed record EmployeeApprovalRoute(
    Guid ApproverEmployeeId,
    Guid ApproverUserId,
    Guid ApproverPositionId,
    string RequiredPermission,
    EmployeeAuthorityPurpose Purpose,
    EmployeeApprovalRouteSource Source,
    int? OwnerOrder,
    // True when the coverage was generated from the position tree: the approver is simply the person's manager.
    bool FromReportingStructure = false);

/// <summary>Input to IEmployeeAuthorityResolver.ResolveApproversAsync: the same question as
/// EmployeeApprovalRouteRequest for many subjects of one legal entity.</summary>
public sealed record EmployeeApprovalRoutesRequest(
    Guid LegalEntityId,
    string RequiredPermission,
    EmployeeAuthorityPurpose Purpose,
    IReadOnlyCollection<Guid> SubjectEmployeeIds);
