using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Commands.BulkImport;

/// <summary>Saves how the current file's columns are used. With <paramref name="Validate"/> it also checks everyone;
/// without it the choices are only kept as a draft.</summary>
public sealed record SaveBulkImportMappingCommand(
    Guid RunId, IReadOnlyList<BulkImportColumnMapping> Mapping, BulkImportOptions Options, bool Validate, int? ExpectedVersion)
    : IRequest<Result<BulkImportRunRef>>;

public sealed class SaveBulkImportMappingCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportMappingService mappings)
    : IRequestHandler<SaveBulkImportMappingCommand, Result<BulkImportRunRef>>
{
    public async Task<Result<BulkImportRunRef>> Handle(SaveBulkImportMappingCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenForChangeAsync(request.RunId, request.ExpectedVersion, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRunRef>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revision = (await repository.ListRevisionsAsync(run.TenantId, run.Id, ct))[^1];
        if (revision.Status == BulkOnboardingRevisionStatus.Frozen)
            return Result<BulkImportRunRef>.Conflict(
                "People from this file were already confirmed, so its mapping can no longer change. Edit the person, or upload a corrected file.");
        if (request.Options.DateFormats.FirstOrDefault(f => BulkImportFieldCatalog.Find(f.Key)?.DataType != BulkImportFieldTypes.Date
                || !BulkImportDateFormats.IsChoice(f.Value)) is { Key: not null } bad)
            return Result<BulkImportRunRef>.Failure($"\"{bad.Value}\" is not a date format for {bad.Key}.");

        var mapping = request.Mapping.OrderBy(m => m.Index).ToList();
        if (request.Validate)
        {
            if (mappings.Check(revision, mapping, run.TenantId) is { } problem)
                return Result<BulkImportRunRef>.UnprocessableEntity(problem);
            await mappings.ApplyAsync(run, revision, mapping, request.Options, ct);
            return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
        }

        revision.MappingJson = BulkImportJson.Write(mapping);
        revision.OptionsJson = BulkImportJson.Write(request.Options);
        runs.Touch(run);
        await repository.SaveChangesAsync(ct);
        return Result<BulkImportRunRef>.Success(BulkImportMapper.Ref(run));
    }
}

public sealed record SaveBulkImportTemplateCommand(
    Guid RunId, string Name, IReadOnlyList<BulkImportColumnMapping> Mapping, BulkImportOptions Options, bool Replace)
    : IRequest<Result<Guid>>;

public sealed class SaveBulkImportTemplateCommandHandler(
    IBulkImportRepository repository, BulkImportRunService runs, ICurrentUser currentUser, IDateTimeProvider clock)
    : IRequestHandler<SaveBulkImportTemplateCommand, Result<Guid>>
{
    public async Task<Result<Guid>> Handle(SaveBulkImportTemplateCommand request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<Guid>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revision = (await repository.ListRevisionsAsync(run.TenantId, run.Id, ct))[^1];
        var headers = BulkImportJson.Read<List<string>>(revision.ColumnsJson);
        var byHeader = new Dictionary<string, string?>();
        foreach (var column in request.Mapping)
        {
            if (column.Index < 0 || column.Index >= headers.Count || (column.FieldKey is not null && BulkImportFieldCatalog.Find(column.FieldKey) is null))
                return Result<Guid>.Failure("The mapping does not match the columns of this file.");
            if (!BulkImportMappingSuggester.IsMetadata(headers[column.Index]))
                byHeader.TryAdd(BulkImportMappingSuggester.Normalize(headers[column.Index]), column.FieldKey);
        }

        var name = request.Name.Trim();
        var template = (await repository.ListTemplatesAsync(run.TenantId, run.LegalEntityId, ct))
            .FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        if (template is not null && !request.Replace)
            return Result<Guid>.Conflict($"A saved mapping named \"{template.Name}\" already exists.");
        if (template is null)
        {
            template = new BulkOnboardingMappingTemplate
            {
                Id = Guid.NewGuid(),
                TenantId = run.TenantId,
                LegalEntityId = run.LegalEntityId,
                Name = name,
                CreatedById = currentUser.UserId,
                CreatedAt = clock.UtcNow,
            };
            repository.Add(template);
        }
        template.MappingJson = BulkImportJson.Write(byHeader);
        template.OptionsJson = BulkImportJson.Write(request.Options);
        template.UpdatedAt = clock.UtcNow;
        try
        {
            await repository.SaveChangesAsync(ct);
        }
        catch (UniqueConstraintConflictException)
        {
            return Result<Guid>.Conflict($"A saved mapping named \"{name}\" already exists.");
        }
        return Result<Guid>.Success(template.Id);
    }
}

public sealed record DeleteBulkImportTemplateCommand(Guid LegalEntityId, Guid TemplateId) : IRequest<Result>;

public sealed class DeleteBulkImportTemplateCommandHandler(
    IBulkImportRepository repository, ICurrentUser currentUser, IDateTimeProvider clock)
    : IRequestHandler<DeleteBulkImportTemplateCommand, Result>
{
    public async Task<Result> Handle(DeleteBulkImportTemplateCommand request, CancellationToken ct)
    {
        var template = (await repository.ListTemplatesAsync(currentUser.TenantId, request.LegalEntityId, ct))
            .FirstOrDefault(t => t.Id == request.TemplateId);
        if (template is null)
            return Result.NotFound("This saved mapping could not be found.");
        template.IsDeleted = true;
        template.DeletedAt = clock.UtcNow;
        await repository.SaveChangesAsync(ct);
        return Result.Success();
    }
}
