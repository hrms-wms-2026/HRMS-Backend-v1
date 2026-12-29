using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Features.Reports.AttendanceAlerts;
using ONEVO.Application.Features.Reports.AttendanceCorrections;
using ONEVO.Application.Features.Reports.ChecklistProgress;
using ONEVO.Application.Features.Reports.EmployeeDirectory;
using ONEVO.Application.Features.Reports.JoinersLeavers;
using ONEVO.Application.Features.Reports.LeaveApprovals;
using ONEVO.Application.Features.Reports.LeaveBalance;
using ONEVO.Application.Features.Reports.LeaveTaken;
using ONEVO.Application.Features.Reports.MeetingAttendance;
using ONEVO.Application.Features.Reports.MilestoneProgress;
using ONEVO.Application.Features.Reports.Productivity;
using ONEVO.Application.Features.Reports.ProjectHours;
using ONEVO.Application.Features.Reports.TaskDelivery;
using ONEVO.Application.Features.Reports.Timesheet;
using ONEVO.Application.Features.TimeAttendance.Reports;

namespace ONEVO.Api.Controllers.Tenant.Reports;

/// <summary>Settings → Reports. Each report has a JSON preview and a file export with the same filters.</summary>
[ApiController]
[Route("api/v1/reports")]
[Authorize(Policy = "TenantPolicy")]
public sealed class ReportsController(IMediator mediator) : ControllerBase
{
    /// <summary>Attendance summary per visible employee for an inclusive range of up to 92 days.</summary>
    [HttpGet("attendance-summary")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> AttendanceSummary(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetAttendanceSummaryReportQuery(from, to, departmentId, search), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The attendance summary as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to choose the
    /// columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("attendance-summary/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportAttendanceSummary(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new ExportAttendanceSummaryReportQuery(from, to, departmentId, search, format, columns), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Attendance alerts: every attendance alert in the range (work date), for the people the caller covers with
    /// attendance:read. Repeat states=... (open, excused, confirmed, converted_to_leave, time_off_returned, time_off_kept: any match) and add
    /// with_deduction to keep only alerts that charge leave.
    /// </summary>
    [HttpGet("attendance-alerts")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> AttendanceAlerts(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? states = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new GetAttendanceAlertsReportQuery(from, to, departmentId, search, states, previewLimit), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full attendance alerts report as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to
    /// choose the columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("attendance-alerts/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportAttendanceAlerts(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? states = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportAttendanceAlertsReportQuery(
            from, to, departmentId, search, format, columns, states), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Attendance corrections: every correction request in the range (work date), for the people the caller covers
    /// with attendance:read. Repeat statuses=... (pending, approved, rejected, cancelled: any match) and add
    /// on_behalf to keep only requests made by someone else for the employee.
    /// </summary>
    [HttpGet("attendance-corrections")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> AttendanceCorrections(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? statuses = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new GetAttendanceCorrectionsReportQuery(from, to, departmentId, search, statuses, previewLimit), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full attendance corrections report as a download. Format is "xlsx" (default) or "csv". Repeat columns=...
    /// to choose the columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("attendance-corrections/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportAttendanceCorrections(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? statuses = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportAttendanceCorrectionsReportQuery(
            from, to, departmentId, search, format, columns, statuses), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Timesheet: hours clocked on tasks per visible employee, local day and task, for an inclusive range of up to
    /// 92 days. Rows are capped at previewLimit (max 500); totals always cover every row.
    /// </summary>
    [HttpGet("timesheet")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> Timesheet(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new GetTimesheetReportQuery(from, to, departmentId, projectId, search, previewLimit), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full timesheet as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to choose the
    /// columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("timesheet/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportTimesheet(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new ExportTimesheetReportQuery(from, to, departmentId, projectId, search, format, columns), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Daily attendance register: one row per visible employee per day for an inclusive range of up to 92 days.
    /// Repeat statuses=... (present, late, absent, leave, pending, off) to narrow it; days off are left out unless
    /// includeDaysOff is set or "off" is asked for. Rows are capped at previewLimit (max 500); totals cover every row.
    /// </summary>
    [HttpGet("daily-register")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> DailyRegister(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? statuses = null,
        [FromQuery] bool includeDaysOff = false,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetDailyRegisterReportQuery(
            from, to, departmentId, search, statuses, includeDaysOff, previewLimit), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full daily register as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to choose the
    /// columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("daily-register/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportDailyRegister(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? statuses = null,
        [FromQuery] bool includeDaysOff = false,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportDailyRegisterReportQuery(
            from, to, departmentId, search, format, columns, statuses, includeDaysOff), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Onboarding &amp; offboarding progress: one row per checklist, as of today. No permission attribute, like the
    /// Employees list: onboarding follows the caller's relationship visibility, and offboarding is only included for
    /// callers with company-wide coverage or employees:offboard (decided in the handler). Repeat states=...
    /// (in_progress, overdue, finished) to narrow it.
    /// </summary>
    [HttpGet("checklist-progress")]
    public async Task<IActionResult> ChecklistProgress(
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? states = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetChecklistProgressReportQuery(departmentId, search, states), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full onboarding &amp; offboarding progress report as a download. Format is "xlsx" (default) or "csv". Repeat
    /// columns=... to choose the columns (row property names); none means all, and employeeNumber + name are always
    /// included.
    /// </summary>
    [HttpGet("checklist-progress/export")]
    public async Task<IActionResult> ExportChecklistProgress(
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? states = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportChecklistProgressReportQuery(
            departmentId, search, format, columns, states), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Employee directory: one row per employee the caller can see in the Employees list, as of today. No permission
    /// attribute, like the Employees list: rows follow the caller's relationship visibility (decided in the handler).
    /// Repeat employmentTypes=... (full_time, part_time, contract, intern) to narrow it.
    /// </summary>
    [HttpGet("employee-directory")]
    public async Task<IActionResult> EmployeeDirectory(
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? employmentTypes = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetEmployeeDirectoryReportQuery(departmentId, search, employmentTypes), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full employee directory as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to choose the
    /// columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("employee-directory/export")]
    public async Task<IActionResult> ExportEmployeeDirectory(
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? employmentTypes = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportEmployeeDirectoryReportQuery(
            departmentId, search, format, columns, employmentTypes), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Joiners &amp; leavers: one row per movement (joined, left, leaving) dated in from..to (max 92 days). No permission
    /// attribute, like the Employees list: joiners follow the caller's relationship visibility, and people who left or
    /// are leaving are only included for callers with company-wide coverage or employees:offboard (decided in the
    /// handler). Repeat movements=... to narrow it.
    /// </summary>
    [HttpGet("joiners-leavers")]
    public async Task<IActionResult> JoinersLeavers(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? movements = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetJoinersLeaversReportQuery(from, to, departmentId, search, movements), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full joiners &amp; leavers report as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to
    /// choose the columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("joiners-leavers/export")]
    public async Task<IActionResult> ExportJoinersLeavers(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? movements = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportJoinersLeaversReportQuery(
            from, to, departmentId, search, format, columns, movements), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Overtime &amp; short hours: one row per visible employee for an inclusive range of up to 92 days, comparing worked
    /// time with required time day by day. Repeat hours=... (overtime, short) to keep only people with overtime and/or
    /// short hours; none means everyone.
    /// </summary>
    [HttpGet("overtime")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> Overtime(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? hours = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetOvertimeReportQuery(from, to, departmentId, search, hours), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full overtime &amp; short hours report as a download. Format is "xlsx" (default) or "csv". Repeat
    /// columns=... to choose the columns (row property names); none means all, and employeeNumber + name are always
    /// included.
    /// </summary>
    [HttpGet("overtime/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportOvertime(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? hours = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportOvertimeReportQuery(
            from, to, departmentId, search, format, columns, hours), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Leave taken: one row per leave request of the employees the caller may see that overlaps from..to (max 92
    /// days). Statuses are repeated statuses= (approved, partly_cancelled, pending, rejected, cancelled); none means all.
    /// previewLimit caps the rows returned (max 500); totalRows and totals cover every row.
    /// </summary>
    [HttpGet("leave-taken")]
    [RequirePermission(PermissionCatalog.Leave.Read)]
    public async Task<IActionResult> GetLeaveTaken(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? leaveTypeId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? statuses = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetLeaveTakenReportQuery(
            from, to, departmentId, leaveTypeId, search, statuses, previewLimit), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// Leave taken as a file: format xlsx (default) or csv; columns are repeated columns= (row property names);
    /// none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("leave-taken/export")]
    [RequirePermission(PermissionCatalog.Leave.Read)]
    public async Task<IActionResult> ExportLeaveTaken(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? leaveTypeId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? statuses = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportLeaveTakenReportQuery(
            from, to, departmentId, leaveTypeId, search, format, columns, statuses), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Leave balance for a year: one row per leave entitlement (employee × leave type) of the employees the caller may
    /// see, in hours as on Leave → Entitlements. negativeOnly keeps only balances below zero.
    /// </summary>
    [HttpGet("leave-balance")]
    [RequirePermission(PermissionCatalog.Leave.Read)]
    public async Task<IActionResult> GetLeaveBalance(
        [FromQuery] int year,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? leaveTypeId = null,
        [FromQuery] string? search = null,
        [FromQuery] bool negativeOnly = false,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetLeaveBalanceReportQuery(
            year, departmentId, leaveTypeId, search, negativeOnly, previewLimit), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// Leave balance as a file: format xlsx (default) or csv; columns are repeated columns= (row property names);
    /// none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("leave-balance/export")]
    [RequirePermission(PermissionCatalog.Leave.Read)]
    public async Task<IActionResult> ExportLeaveBalance(
        [FromQuery] int year,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? leaveTypeId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] bool negativeOnly = false,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportLeaveBalanceReportQuery(
            year, departmentId, leaveTypeId, search, format, columns, negativeOnly), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Productivity summary: one row per employee the caller may see, from the activity daily summaries between from
    /// and to (max 92 days). Today and later are not counted; countedTo says the last day included.
    /// </summary>
    [HttpGet("productivity")]
    [RequirePermission(PermissionCatalog.Monitoring.Read)]
    public async Task<IActionResult> GetProductivity(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetProductivitySummaryQuery(from, to, departmentId, search), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// Productivity summary as a file: format xlsx (default) or csv; columns are repeated columns= (row property
    /// names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("productivity/export")]
    [RequirePermission(PermissionCatalog.Monitoring.Read)]
    public async Task<IActionResult> ExportProductivity(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportProductivitySummaryQuery(from, to, departmentId, search, format, columns), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Task delivery: one row per visible employee for an inclusive range of up to 92 days, with tasks completed in the
    /// range (on time or late against the due date) and tasks open and overdue now. Repeat show=... (overdue, late) to
    /// keep only people with overdue tasks and/or late completions; projectId narrows the tasks counted.
    /// </summary>
    [HttpGet("task-delivery")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> TaskDelivery(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? show = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetTaskDeliveryReportQuery(from, to, departmentId, projectId, search, show), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full task delivery report as a download. Format is "xlsx" (default) or "csv". Repeat columns=... to choose
    /// the columns (row property names); none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("task-delivery/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportTaskDelivery(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? show = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportTaskDeliveryReportQuery(
            from, to, departmentId, projectId, search, format, columns, show), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Project hours: every task the caller's visible people clocked time on in an inclusive range of up to 92 days,
    /// with its estimate, time logged in the range and total time logged. Repeat budget=... (over, within, none) to
    /// narrow it; projectId narrows the tasks and departmentId whose time counts.
    /// </summary>
    [HttpGet("project-hours")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ProjectHours(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? budget = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new GetProjectHoursReportQuery(from, to, departmentId, projectId, search, budget), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// Project hours as a file: format xlsx (default) or csv; columns are repeated columns= (row property names); none
    /// means all, and taskId + task are always included.
    /// </summary>
    [HttpGet("project-hours/export")]
    [RequirePermission(PermissionCatalog.Attendance.Read)]
    public async Task<IActionResult> ExportProjectHours(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? budget = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportProjectHoursReportQuery(
            from, to, departmentId, projectId, search, format, columns, budget), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Meeting attendance: one row per person per meeting occurrence that started in the range and has ended, for the
    /// caller and the people below them in their current reporting line (caller's legal entity). There is deliberately
    /// no permission attribute: like the profile's meeting attendance view, who may be listed is the reporting line
    /// alone, decided in the handler, with no role or HR shortcut. Repeat outcomes=... (joined, no_join_recorded,
    /// unknown, not_tracked: any match) and add late_or_left_early to keep only late joins or early leaves.
    /// </summary>
    [HttpGet("meeting-attendance")]
    public async Task<IActionResult> MeetingAttendance(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? outcomes = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(
            new GetMeetingAttendanceReportQuery(from, to, departmentId, search, outcomes, previewLimit), ct);
        return result.IsSuccess
            ? Ok(result.Value)
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// The full meeting attendance report as a download, with the same reporting-line visibility. Format is "xlsx"
    /// (default) or "csv". Repeat columns=... to choose the columns (row property names); none means all, and
    /// employeeNumber + name are always included.
    /// </summary>
    [HttpGet("meeting-attendance/export")]
    public async Task<IActionResult> ExportMeetingAttendance(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? outcomes = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportMeetingAttendanceReportQuery(
            from, to, departmentId, search, format, columns, outcomes), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Leave approvals: one row per leave request submitted in from..to (local days, max 92) by the employees the caller
    /// may see with leave:read, with its approvers, the final decision and how long it took. Repeat statuses=...
    /// (pending, approved, rejected, cancelled: any match) and add waiting_over_2_days to keep only requests waiting
    /// longer than 2 days.
    /// </summary>
    [HttpGet("leave-approvals")]
    [RequirePermission(PermissionCatalog.Leave.Read)]
    public async Task<IActionResult> LeaveApprovals(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? leaveTypeId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? statuses = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetLeaveApprovalsReportQuery(
            from, to, departmentId, leaveTypeId, search, statuses, previewLimit), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// Leave approvals as a file: format xlsx (default) or csv; columns are repeated columns= (row property names);
    /// none means all, and employeeNumber + name are always included.
    /// </summary>
    [HttpGet("leave-approvals/export")]
    [RequirePermission(PermissionCatalog.Leave.Read)]
    public async Task<IActionResult> ExportLeaveApprovals(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? departmentId = null,
        [FromQuery] Guid? leaveTypeId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? statuses = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportLeaveApprovalsReportQuery(
            from, to, departmentId, leaveTypeId, search, format, columns, statuses), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Milestone progress: one row per milestone of the active projects the caller is an active member of whose dates
    /// overlap from..to (max 92 days), plus every Draft milestone. There is deliberately no permission attribute: like
    /// the Projects screen, which projects are listed is membership alone, decided in the handler. Repeat statuses=...
    /// (draft, active, complete, achieved: any match) and add running_late to keep only Active milestones past their end.
    /// </summary>
    [HttpGet("milestone-progress")]
    public async Task<IActionResult> MilestoneProgress(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string[]? statuses = null,
        [FromQuery] int? previewLimit = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new GetMilestoneProgressReportQuery(
            from, to, projectId, search, statuses, previewLimit), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    /// <summary>
    /// Milestone progress as a file: format xlsx (default) or csv; columns are repeated columns= (row property names);
    /// none means all, and project + milestone are always included.
    /// </summary>
    [HttpGet("milestone-progress/export")]
    public async Task<IActionResult> ExportMilestoneProgress(
        [FromQuery] DateOnly from,
        [FromQuery] DateOnly to,
        [FromQuery] Guid? projectId = null,
        [FromQuery] string? search = null,
        [FromQuery] string? format = null,
        [FromQuery] string[]? columns = null,
        [FromQuery] string[]? statuses = null,
        CancellationToken ct = default)
    {
        var result = await mediator.Send(new ExportMilestoneProgressReportQuery(
            from, to, projectId, search, format, columns, statuses), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var file = result.Value!;
        return File(file.Content, file.ContentType, file.FileName);
    }
}
