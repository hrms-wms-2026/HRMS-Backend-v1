using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.BulkImport;

/// <summary>An empty roster with the usual columns and one example person.</summary>
public sealed record GetBulkImportTemplateQuery(string Format) : IRequest<Result<BulkImportFile>>;

public sealed class GetBulkImportTemplateQueryHandler : IRequestHandler<GetBulkImportTemplateQuery, Result<BulkImportFile>>
{
    /// <summary>Address, emergency contact and bank columns are recognised too, but would bury the ones HR needs.</summary>
    private static readonly IReadOnlyList<BulkImportField> Columns = BulkImportFieldCatalog.All
        .Where(f => f.Category == BulkImportFieldCatalog.Employment || f.Required || f.Key == BulkImportFieldCatalog.Phone).ToList();

    public Task<Result<BulkImportFile>> Handle(GetBulkImportTemplateQuery request, CancellationToken ct) =>
        Task.FromResult(request.Format?.ToLowerInvariant() is BulkImportExporter.Csv or BulkImportExporter.Xlsx
            ? Result<BulkImportFile>.Success(Build(request.Format.ToLowerInvariant()))
            : Result<BulkImportFile>.Failure("Unsupported template format. Use 'csv' or 'xlsx'."));

    private static BulkImportFile Build(string format) => new(
        BulkImportExporter.Write(format, "Employees", Columns.Select(f => f.Label).ToList(), [Columns.Select(f => f.Example).ToList()]),
        BulkImportFileService.ContentType(format), $"bulk-onboarding-template.{format}");
}
