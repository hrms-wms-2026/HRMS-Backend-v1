using ONEVO.Application.Common.Authorization;

namespace ONEVO.Infrastructure.Persistence.Seeders;

/// <summary>
/// Development-only: pure data describing the org structure of the "dapi" smoke tenant -
/// departments, positions, reporting lines, seat counts and the system role each position
/// grants at onboarding. It mirrors the structure used for the onboarding form and CSV bulk
/// onboarding (DEC-151, DEC-169, DEC-174), so local bulk-onboarding runs match what UAT will
/// be set up with. No people are seeded here apart from placing the tenant owner; employees
/// come in through bulk onboarding. Consumed by DapiOrgStructureSeeder. No DB access here.
/// </summary>
public sealed record DapiDepartmentDef(string Code, string Name);

public sealed record DapiPositionDef(
    string Code,
    string Name,
    string DepartmentCode,
    string? ReportsToPositionCode,
    int MaxOccupancy,
    string DefaultRoleName);

public static class DapiOrgStructureData
{
    public const string AdminDept = "ADMD";
    public const string ExecDept = "EXECD";
    public const string EngineeringDept = "ENGD";
    public const string HrDept = "HRD";
    public const string MarketingDept = "MKTD";

    public static readonly IReadOnlyList<DapiDepartmentDef> Departments =
    [
        new(AdminDept, "Admin department"),
        new(ExecDept, "Executive department"),
        new(EngineeringDept, "Engineering department"),
        new(HrDept, "HR department"),
        new(MarketingDept, "Marketing department"),
    ];

    public const string RoleHrManager = "HR Manager";
    public const string RoleGeneralManager = "General Manager";
    public const string RoleManager = "Manager";
    public const string RoleEmployee = "Employee";

    // Position.Code is capped at varchar(5) in the schema (see PositionConfiguration.cs), so
    // every code below - including the reports-to references - must stay within that limit.
    public const string AdminPosition = "ADMP";
    public const string CeoPosition = "CEOP";
    public const string ManagerPosition = "MGRP";
    public const string HrPosition = "HRP";
    public const string TeamLeadPosition = "TLP";
    public const string ProjectCoordinatorPosition = "PCP";
    public const string DeveloperPosition = "DEVP";
    public const string MarketingLeadPosition = "MKLP";
    public const string MarketingExecutivePosition = "MKEP";

    /// <summary>The tenant owner is placed in this position (the top of the reporting line).</summary>
    public const string OwnerPosition = AdminPosition;

    // Names must match the onboarding form and CSV exactly: bulk onboarding matches department
    // and position names (case-insensitive), not codes.
    public static readonly IReadOnlyList<DapiPositionDef> Positions =
    [
        new(AdminPosition, "admin", AdminDept, null, 10, RoleGeneralManager),
        new(CeoPosition, "CEO", ExecDept, AdminPosition, 1, RoleGeneralManager),
        new(ManagerPosition, "Manager", ExecDept, CeoPosition, 10, RoleManager),
        new(HrPosition, "HR", HrDept, CeoPosition, 10, RoleHrManager),
        new(TeamLeadPosition, "Team lead", EngineeringDept, ManagerPosition, 10, RoleManager),
        new(ProjectCoordinatorPosition, "Project coordinator", EngineeringDept, ManagerPosition, 10, RoleManager),
        new(DeveloperPosition, "Developer", EngineeringDept, TeamLeadPosition, 10, RoleEmployee),
        new(MarketingLeadPosition, "Marketing lead", MarketingDept, ManagerPosition, 10, RoleManager),
        new(MarketingExecutivePosition, "Marketing executive", MarketingDept, MarketingLeadPosition, 10, RoleEmployee),
    ];

    public static readonly IReadOnlyList<string> HrManagerPermissionCodes =
    [
        PermissionCatalog.Org.Read, PermissionCatalog.Org.Manage, PermissionCatalog.Employees.Write, PermissionCatalog.Checklists.Manage,
        PermissionCatalog.Roles.Read, PermissionCatalog.Calendar.Read, PermissionCatalog.Leave.Read, PermissionCatalog.Leave.Manage, PermissionCatalog.Leave.Approve
    ];

    public static readonly IReadOnlyList<string> GeneralManagerPermissionCodes =
    [
        PermissionCatalog.Org.Read, PermissionCatalog.Org.Manage, PermissionCatalog.Roles.Read,
        PermissionCatalog.Calendar.Read, PermissionCatalog.Leave.Read, PermissionCatalog.Leave.Approve, PermissionCatalog.Attendance.Approve, PermissionCatalog.Monitoring.Read,
        PermissionCatalog.Projects.Create
    ];

    public static readonly IReadOnlyList<string> ManagerPermissionCodes =
    [
        // attendance:approve: managers review their own team's attendance requests and alerts (identity checks
        // included); without it every case skips them and lands on the owner at the top of the chain.
        PermissionCatalog.Leave.Approve, PermissionCatalog.Attendance.Approve, PermissionCatalog.Calendar.Read,
        PermissionCatalog.Projects.Create
    ];

    /// <summary>Employee is the baseline organizational role: no explicit permissions. Universal
    /// self-service (own profile/attendance/leave/tasks) is already granted to every authenticated
    /// user automatically by ModuleAutoGrants - see PermissionResolver - so nothing needs to be
    /// seeded here. Mirrors DefaultRoleSeeder's real-tenant "Employee" role.</summary>
    public static readonly IReadOnlyList<string> EmployeePermissionCodes = [];
}
