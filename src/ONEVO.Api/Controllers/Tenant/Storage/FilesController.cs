using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEVO.Api.Contracts.Storage;
using ONEVO.Application.Features.Storage.File.Commands.DeleteFile;
using ONEVO.Application.Features.Storage.File.Commands.UploadFile;
using ONEVO.Application.Features.Storage.File.Queries.GetFile;

namespace ONEVO.Api.Controllers.Tenant.Storage;

[ApiController]
[Route("api/v1/files")]
[Authorize(Policy = "TenantPolicy")]
public sealed class FilesController : ControllerBase
{
    private readonly IMediator _mediator;

    public FilesController(IMediator mediator) => _mediator = mediator;

    [HttpPost]
    [RequestSizeLimit(26 * 1024 * 1024)]
    public async Task<IActionResult> Upload([FromForm] UploadFileFormRequest request, CancellationToken ct)
    {
        await using var stream = request.File.OpenReadStream();
        var result = await _mediator.Send(
            new UploadFileCommand(request.Purpose, request.File.FileName, request.File.ContentType, stream), ct);

        return result.IsSuccess
            ? StatusCode(201, new UploadFileViewModel(
                result.Value!.Id,
                result.Value.OriginalFileName,
                result.Value.FileSizeBytes,
                result.Value.ContentType))
            : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpDelete("{fileId:guid}")]
    public async Task<IActionResult> Delete(Guid fileId, CancellationToken ct)
    {
        var result = await _mediator.Send(new DeleteFileCommand(fileId), ct);
        return result.IsSuccess ? NoContent() : Problem(result.Error, statusCode: result.StatusCode ?? 400);
    }

    [HttpGet("{fileId:guid}")]
    public async Task<IActionResult> Get(Guid fileId, CancellationToken ct)
    {
        var result = await _mediator.Send(
            new GetFileQuery(fileId, Request.Headers.IfNoneMatch.ToString()), ct);
        if (!result.IsSuccess)
            return Problem(result.Error, statusCode: result.StatusCode ?? 400);

        var download = result.Value!;
        if (download.IsPrivateCacheableAvatar)
        {
            Response.Headers.CacheControl = "private, max-age=900";
            Response.Headers.ETag = download.ETag;
            // Origin too: an <img> load (no Origin, so no CORS headers) must not be reused from the
            // browser cache for a later XHR/fetch of the same URL, which needs the CORS headers.
            Response.Headers.Vary = "Cookie, Origin";
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            // Set here, not only in UserFileResponseFilter: the 304 below is not a FileResult, so the
            // filter skips it and the middleware's same-origin CORP would go out instead. The browser
            // merges a 304's headers into the cached image, which then blocks the cross-port <img>
            // (web :4200 -> API :7229) once max-age runs out, and the avatar falls back to initials.
            Response.Headers["Cross-Origin-Resource-Policy"] = "same-site";
        }

        if (download.NotModified)
            return StatusCode(StatusCodes.Status304NotModified);

        Response.ContentLength = download.ContentLength;
        return File(download.Content!, download.ContentType);
    }
}
