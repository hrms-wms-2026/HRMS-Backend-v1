using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Configuration;
using ONEVO.Api.Contracts.CoreHr.BulkOnboarding;
using ONEVO.Api.Filters;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.BulkImport;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;

namespace ONEVO.Api.Controllers.Tenant.CoreHr;

/// <summary>Import runs: upload a roster, map its columns, resolve problems, review, confirm, and correct it with
/// later files. Everything before "finalize" is staged; employees and the organization change only after it.</summary>
[ApiController]
[Route("api/v1/onboarding/bulk-batches")]
[Authorize(Policy = "TenantPolicy")]
public class BulkOnboardingController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(
        [FromQuery] Guid legalEntityId, [FromQuery] string? tab, [FromQuery] string? search, [FromQuery] string? status,
        [FromQuery] Guid? createdById, [FromQuery] DateOnly? createdFrom, [FromQuery] DateOnly? createdTo,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Reply(await mediator.Send(new ListBulkImportsQuery(new BulkImportRunFilter(
            legalEntityId, tab ?? "all", search, status, createdById, createdFrom, createdTo, page, pageSize)), ct));

    [HttpPost]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [RequestSizeLimit(RequestBodyLimits.BulkOnboardingFile)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Upload([FromForm] UploadBulkImportRequest request, CancellationToken ct = default)
    {
        if (await ReadAsync(request.File, ct) is not { } content)
            return FileProblem(request.File);
        var result = await mediator.Send(new UploadBulkImportCommand(
            request.LegalEntityId, request.File!.FileName, content, request.SheetName, request.HeaderRow), ct);
        return result.IsSuccess ? CreatedAtAction(nameof(GetById), new { id = result.Value!.Id }, result.Value) : Reply(result);
    }

    [HttpGet("template")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    public async Task<IActionResult> GetTemplate([FromQuery] string format, CancellationToken ct = default) =>
        Download(await mediator.Send(new GetBulkImportTemplateQuery(format), ct));

    [HttpGet("mapping-templates")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<IReadOnlyList<BulkImportTemplateResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListMappingTemplates([FromQuery] Guid legalEntityId, CancellationToken ct = default) =>
        Reply(await mediator.Send(new ListBulkImportTemplatesQuery(legalEntityId), ct));

    [HttpDelete("mapping-templates/{templateId:guid}")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    public async Task<IActionResult> DeleteMappingTemplate(Guid templateId, [FromQuery] Guid legalEntityId, CancellationToken ct = default)
    {
        var result = await mediator.Send(new DeleteBulkImportTemplateCommand(legalEntityId, templateId), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportQuery(id), ct));

    [HttpPut("{id:guid}/step")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SetStep(Guid id, [FromBody] SetBulkImportStepRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new SetBulkImportStepCommand(id, request.Step), ct));

    [HttpPost("{id:guid}/revisions")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [RequestSizeLimit(RequestBodyLimits.BulkOnboardingFile)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> UploadRevision(
        Guid id, [FromForm] UploadBulkImportRevisionRequest request, CancellationToken ct = default) =>
        await ReadAsync(request.File, ct) is not { } content ? FileProblem(request.File)
            : Reply(await mediator.Send(new UploadBulkImportRevisionCommand(
                id, request.File!.FileName, content, request.SheetName, request.HeaderRow, request.UploadMode, request.ReuseMapping,
                request.DateFormat, request.DetectDifferences, request.ExpectedVersion), ct));

    [HttpPut("{id:guid}/source")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [RequestSizeLimit(RequestBodyLimits.BulkOnboardingFile)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReplaceSource(
        Guid id, [FromForm] ReplaceBulkImportSourceRequest request, CancellationToken ct = default)
    {
        var content = await ReadAsync(request.File, ct);
        if (request.File is not null && content is null)
            return FileProblem(request.File);
        return Reply(await mediator.Send(new ReplaceBulkImportSourceCommand(
            id, request.File?.FileName, content, request.SheetName, request.HeaderRow, request.ExpectedVersion), ct));
    }

    [HttpGet("{id:guid}/mapping")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportMappingResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMapping(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportMappingQuery(id), ct));

    [HttpPut("{id:guid}/mapping")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveMapping(Guid id, [FromBody] SaveBulkImportMappingRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new SaveBulkImportMappingCommand(
            id, request.Mapping, request.Options, request.Validate, request.ExpectedVersion), ct));

    [HttpPost("{id:guid}/mapping-templates")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<Guid>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SaveMappingTemplate(
        Guid id, [FromBody] SaveBulkImportTemplateRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new SaveBulkImportTemplateCommand(id, request.Name, request.Mapping, request.Options, request.Replace), ct);
        return result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{id:guid}/records")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRecordListResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListRecords(
        Guid id, [FromQuery] string? status, [FromQuery] string? search, [FromQuery] string? issueGroup,
        [FromQuery] bool currentRevisionOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Reply(await mediator.Send(new ListBulkImportRecordsQuery(id, status, search, issueGroup, currentRevisionOnly, page, pageSize), ct));

    [HttpPatch("{id:guid}/records")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> EditRecords(Guid id, [FromBody] EditBulkImportRecordsRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new EditBulkImportRecordsCommand(id, request.RecordIds, request.Changes, request.ExpectedVersion), ct));

    [HttpGet("{id:guid}/records/{recordId:guid}")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRecordResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRecord(Guid id, Guid recordId, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportRecordQuery(id, recordId), ct));

    [HttpPost("{id:guid}/records/{recordId:guid}/link")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> LinkRecord(
        Guid id, Guid recordId, [FromBody] LinkBulkImportRecordRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new LinkBulkImportRecordCommand(id, recordId, request.SameAsRecordId, request.ExpectedVersion), ct));

    [HttpGet("{id:guid}/options")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportOptionsResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetOptions(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportOptionsQuery(id), ct));

    [HttpGet("{id:guid}/managers")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<IReadOnlyList<BulkImportOption>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchManagers(Guid id, [FromQuery] string? search, CancellationToken ct = default) =>
        Reply(await mediator.Send(new SearchBulkImportManagersQuery(id, search), ct));

    [HttpPost("{id:guid}/org-changes")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> StageOrgChange(Guid id, [FromBody] StageBulkImportOrgChangeRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new StageBulkImportOrgChangeCommand(
            id, request.Type, request.Name, request.Code, request.DepartmentRef, request.ParentDepartmentId, request.ReportsToPositionId,
            request.PositionId, request.Capacity, request.ApplyToRecordIds ?? [], request.ExpectedVersion), ct));

    [HttpDelete("{id:guid}/org-changes/{proposalId:guid}")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> RemoveOrgChange(
        Guid id, Guid proposalId, [FromQuery] int? expectedVersion, CancellationToken ct = default) =>
        Reply(await mediator.Send(new RemoveBulkImportOrgChangeCommand(id, proposalId, expectedVersion), ct));

    [HttpGet("{id:guid}/hierarchy")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportHierarchyResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHierarchy(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportHierarchyQuery(id), ct));

    [HttpGet("{id:guid}/differences")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<IReadOnlyList<BulkImportDifferencePerson>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListDifferences(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new ListBulkImportDifferencesQuery(id), ct));

    [HttpPost("{id:guid}/decisions")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Decide(Guid id, [FromBody] DecideBulkImportDifferencesRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new DecideBulkImportDifferencesCommand(id, request.Decisions, request.ExpectedVersion), ct));

    [HttpPost("{id:guid}/preflight")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportPreflightResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Preflight(Guid id, [FromBody] PreflightBulkImportRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new PreflightBulkImportCommand(id, request.ExpectedVersion), ct));

    [HttpPost("{id:guid}/finalize")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [Idempotent]
    [ProducesResponseType<BulkImportJobStartedResponse>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Finalize(Guid id, [FromBody] FinalizeBulkImportRequest request, CancellationToken ct = default)
    {
        var result = await mediator.Send(new FinalizeBulkImportCommand(
            id, request.PlanId, request.AcknowledgeCreates, request.AcknowledgeUpdates), ct);
        return result.IsSuccess
            ? AcceptedAtAction(nameof(GetJob), new { id }, new BulkImportJobStartedResponse(result.Value))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{id:guid}/job")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportJobResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetJob(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportJobQuery(id), ct));

    [HttpPost("{id:guid}/archive")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Archive(Guid id, [FromBody] ArchiveBulkImportRequest request, CancellationToken ct = default) =>
        Reply(await mediator.Send(new ArchiveBulkImportCommand(id, request.AcknowledgeUnresolved), ct));

    [HttpPost("{id:guid}/restore")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<BulkImportRunRef>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Restore(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new RestoreBulkImportCommand(id), ct));

    [HttpGet("{id:guid}/downloads/{kind}")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    public async Task<IActionResult> DownloadFile(
        Guid id, string kind, [FromQuery] int? revision, [FromQuery] string format = "xlsx", CancellationToken ct = default) =>
        Download(await mediator.Send(new DownloadBulkImportQuery(id, kind, revision, format), ct));

    [HttpGet("{id:guid}/history")]
    [RequirePermission(PermissionCatalog.Employees.Write)]
    [ProducesResponseType<IReadOnlyList<BulkImportEventResponse>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory(Guid id, CancellationToken ct = default) =>
        Reply(await mediator.Send(new GetBulkImportHistoryQuery(id), ct));

    private IActionResult Reply<T>(Result<T> result) where T : class =>
        result.IsSuccess ? Ok(result.Value) : Problem(result.Error, statusCode: result.StatusCode ?? 400);

    private IActionResult Download(Result<BulkImportFile> result)
    {
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);
        // Personal data: no browser or proxy may keep a copy.
        Response.Headers.CacheControl = "no-store";
        return File(result.Value!.Content, result.Value.ContentType, result.Value.FileName);
    }

    private static async Task<byte[]?> ReadAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0 || file.Length > RequestBodyLimits.BulkOnboardingFileMaxBytes)
            return null;
        using var memory = new MemoryStream((int)file.Length);
        await file.CopyToAsync(memory, ct);
        return memory.ToArray();
    }

    private ObjectResult FileProblem(IFormFile? file) => Problem(
        file is null || file.Length == 0 ? "A .csv or .xlsx file is required." : "The file must be 5 MB or smaller.", statusCode: 400);
}
