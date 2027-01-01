using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Models;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.BulkOnboarding.Services;
using ONEVO.Domain.Features.CoreHr.Entities;
using Fields = ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers.BulkImportFieldCatalog;

namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Queries.BulkImport;

/// <summary>The latest file's columns with their samples, suggestions and saved choices.</summary>
public sealed record GetBulkImportMappingQuery(Guid RunId) : IRequest<Result<BulkImportMappingResponse>>;

public sealed class GetBulkImportMappingQueryHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportCodec codec, BulkImportMapper mapper)
    : IRequestHandler<GetBulkImportMappingQuery, Result<BulkImportMappingResponse>>
{
    private const int PreviewRows = 5;

    public async Task<Result<BulkImportMappingResponse>> Handle(GetBulkImportMappingQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportMappingResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var revisions = await repository.ListRevisionsAsync(run.TenantId, run.Id, ct);
        var revision = revisions[^1];
        var headers = BulkImportJson.Read<List<string>>(revision.ColumnsJson);
        var saved = BulkImportJson.Read<List<BulkImportColumnMapping>>(revision.MappingJson).ToDictionary(m => m.Index, m => m.FieldKey);
        var suggested = BulkImportMappingSuggester.Suggest(headers, Fields.All).ToDictionary(s => s.Index, s => s.FieldKey);
        // What HR chose for the same header last time beats a guess from its name.
        if (revisions.Count > 1)
        {
            var before = BulkImportMappingService.ByHeader(revisions[^2]);
            for (var i = 0; i < headers.Count; i++)
                if (before.TryGetValue(BulkImportMappingSuggester.Normalize(headers[i]), out var key) && !BulkImportMappingSuggester.IsMetadata(headers[i]))
                {
                    if (key is null)
                        suggested.Remove(i);
                    else
                        suggested[i] = key;
                }
        }

        var allowed = Fields.Allowed(mapper.CanReadSensitive);
        var cells = (await repository.ListRevisionRowsAsync(run.TenantId, revision.Id, ct)).OrderBy(r => r.RowNumber).Select(codec.Cells).ToList();
        string Cell(string[] row, int column)
        {
            var text = column < row.Length ? row[column] : string.Empty;
            var isSensitive = new[] { saved.GetValueOrDefault(column), suggested.GetValueOrDefault(column) }
                .Any(k => Fields.Find(k) is { Sensitive: true } field && (!mapper.CanReadSensitive || field.Key == Fields.BankAccountNumber));
            return isSensitive ? BulkImportMapper.Mask(text) : text;
        }

        var columns = headers.Select((header, index) =>
        {
            var values = cells.Select(r => index < r.Length ? r[index] : string.Empty).Where(v => v.Length > 0).ToList();
            var detected = BulkImportDates.Detect(values);
            string? Permitted(string? key) => allowed.Any(f => f.Key == key) ? key : null;
            return new BulkImportColumnResponse(
                index, header, cells.Select(r => Cell(r, index)).Where(v => v.Length > 0).Distinct().Take(PreviewRows).ToList(),
                Permitted(saved.GetValueOrDefault(index)), Permitted(suggested.GetValueOrDefault(index)),
                BulkImportMappingSuggester.IsMetadata(header), detected, detected == "none" ? null : values.FirstOrDefault());
        }).ToList();

        return Result<BulkImportMappingResponse>.Success(new BulkImportMappingResponse(
            revision.RevisionNumber, run.EditVersion, revision.FileName, revision.FileSizeBytes,
            BulkImportJson.Read<List<string>>(revision.SheetNamesJson), revision.SheetName, revision.HeaderRowNumber, revision.FileRowCount,
            columns, cells.Take(PreviewRows).Select(IReadOnlyList<string> (r) => headers.Select((_, i) => Cell(r, i)).ToList()).ToList(),
            BulkImportJson.Read<BulkImportOptions>(revision.OptionsJson), allowed.Select(BulkImportMapper.Field).ToList(),
            revision.MappingJson is not null, revision.Status == BulkOnboardingRevisionStatus.Frozen, revision.DetectDifferences));
    }
}

public sealed record ListBulkImportTemplatesQuery(Guid LegalEntityId) : IRequest<Result<IReadOnlyList<BulkImportTemplateResponse>>>;

public sealed class ListBulkImportTemplatesQueryHandler(IBulkImportRepository repository, ICurrentUser currentUser)
    : IRequestHandler<ListBulkImportTemplatesQuery, Result<IReadOnlyList<BulkImportTemplateResponse>>>
{
    public async Task<Result<IReadOnlyList<BulkImportTemplateResponse>>> Handle(ListBulkImportTemplatesQuery request, CancellationToken ct) =>
        Result<IReadOnlyList<BulkImportTemplateResponse>>.Success(
            (await repository.ListTemplatesAsync(currentUser.TenantId, request.LegalEntityId, ct)).Select(t => new BulkImportTemplateResponse(
                t.Id, t.Name, BulkImportJson.Read<Dictionary<string, string?>>(t.MappingJson),
                BulkImportJson.Read<BulkImportOptions>(t.OptionsJson), t.CreatedAt)).ToList());
}

/// <param name="Status">all, ready, unresolved, onboarded, existing, updated, needs_review, identical or differences.</param>
/// <param name="CurrentRevisionOnly">Only people of the latest file, as its review shows them.</param>
public sealed record ListBulkImportRecordsQuery(
    Guid RunId, string? Status, string? Search, string? IssueGroup, bool CurrentRevisionOnly, int Page, int PageSize)
    : IRequest<Result<BulkImportRecordListResponse>>;

public sealed class ListBulkImportRecordsQueryHandler(
    IBulkImportRepository repository, BulkImportRunService runs, BulkImportMapper mapper)
    : IRequestHandler<ListBulkImportRecordsQuery, Result<BulkImportRecordListResponse>>
{
    public async Task<Result<BulkImportRecordListResponse>> Handle(ListBulkImportRecordsQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRecordListResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var all = await repository.ListRecordsAsync(run.TenantId, run.Id, ct);
        var rows = (await repository.ListLatestRowsAsync(run.TenantId, run.Id, ct)).Where(r => r.RecordId is not null)
            .ToDictionary(r => r.RecordId!.Value);
        var scope = request.CurrentRevisionOnly ? all.Where(r => r.LatestRevisionNumber == run.CurrentRevisionNumber).ToList() : all;
        string? Class(BulkOnboardingBatchRow r) => rows.GetValueOrDefault(r.Id)?.Classification;

        var matches = scope.Where(r => request.Status switch
        {
            "ready" => r.RecordStatus == BulkOnboardingRecordStatus.Ready,
            "unresolved" => BulkImportRunService.IsOutstanding(r),
            "onboarded" => r.OnboardedAt is not null,
            "existing" => r.RecordStatus == BulkOnboardingRecordStatus.Existing,
            "updated" => r.EmployeeUpdatedAt is not null || r.UpdateStatus is not (BulkOnboardingUpdateStatus.None or BulkOnboardingUpdateStatus.Identical),
            "needs_review" => r.UpdateStatus == BulkOnboardingUpdateStatus.NeedsReview,
            "identical" => Class(r) == BulkOnboardingClassification.Identical,
            "differences" => Class(r) == BulkOnboardingClassification.Differences,
            _ => true,
        });
        if (request.IssueGroup is { Length: > 0 } group)
            matches = matches.Where(r => r.OnboardedAt is null && rows.TryGetValue(r.Id, out var row)
                && BulkImportCodec.Issues(row).Any(i => i.Blocking && BulkImportIssueGroups.For(i.Code) == group));
        if (request.Search?.Trim() is { Length: > 0 } search)
            matches = matches.Where(r => new[] { r.DisplayName, r.WorkEmail, r.EmployeeNumber }
                .Any(t => t?.Contains(search, StringComparison.OrdinalIgnoreCase) == true));

        var found = matches.OrderBy(r => r.RowNumber).ToList();
        var page = Math.Max(1, request.Page);
        var size = Math.Clamp(request.PageSize, 1, 200);
        var outstanding = scope.Where(BulkImportRunService.IsOutstanding).Select(r => rows.GetValueOrDefault(r.Id)).OfType<BulkOnboardingRevisionRow>();
        return Result<BulkImportRecordListResponse>.Success(new BulkImportRecordListResponse(
            found.Skip((page - 1) * size).Take(size).Select(r => mapper.Record(r, rows.GetValueOrDefault(r.Id))).ToList(),
            found.Count, page, size, BulkImportMapper.Counts(scope), BulkImportMapper.Groups(outstanding), run.EditVersion));
    }
}

public sealed record GetBulkImportRecordQuery(Guid RunId, Guid RecordId) : IRequest<Result<BulkImportRecordResponse>>;

public sealed class GetBulkImportRecordQueryHandler(BulkImportRunService runs, BulkImportMapper mapper)
    : IRequestHandler<GetBulkImportRecordQuery, Result<BulkImportRecordResponse>>
{
    public async Task<Result<BulkImportRecordResponse>> Handle(GetBulkImportRecordQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportRecordResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var state = await runs.LoadAsync(opened.Value!, ct);
        return state.Candidate(request.RecordId) is { } candidate
            ? Result<BulkImportRecordResponse>.Success(mapper.RecordDetail(state, candidate))
            : Result<BulkImportRecordResponse>.NotFound("This person could not be found in the import.");
    }
}

public sealed record BulkImportDifferencePerson(BulkImportRecordListItem Record, IReadOnlyList<BulkImportDifferenceResponse> Differences);

/// <summary>Existing employees whose file values differ, with every difference and what was decided about it.</summary>
public sealed record ListBulkImportDifferencesQuery(Guid RunId) : IRequest<Result<IReadOnlyList<BulkImportDifferencePerson>>>;

public sealed class ListBulkImportDifferencesQueryHandler(BulkImportRunService runs, BulkImportMapper mapper, IBulkImportRepository repository)
    : IRequestHandler<ListBulkImportDifferencesQuery, Result<IReadOnlyList<BulkImportDifferencePerson>>>
{
    public async Task<Result<IReadOnlyList<BulkImportDifferencePerson>>> Handle(ListBulkImportDifferencesQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<IReadOnlyList<BulkImportDifferencePerson>>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var run = opened.Value!;
        var state = await runs.LoadAsync(run, ct);
        // Deciding compares against what was shown, so what is shown is stored.
        if (run.ArchivedAt is null && run.RunStatus != BulkOnboardingRunStatus.Processing)
            await repository.SaveChangesAsync(ct);
        return Result<IReadOnlyList<BulkImportDifferencePerson>>.Success(state.Candidates
            .Where(c => c.Existing is not null && c.Differences.Count > 0).OrderBy(c => c.Record.RowNumber)
            .Select(c => new BulkImportDifferencePerson(mapper.Record(c.Record, c.Row), mapper.Differences(state, c))).ToList());
    }
}

/// <summary>What a person's department, position, work mode and so on can be set to, staged changes included.</summary>
public sealed record GetBulkImportOptionsQuery(Guid RunId) : IRequest<Result<BulkImportOptionsResponse>>;

public sealed class GetBulkImportOptionsQueryHandler(BulkImportRunService runs, ICurrentUser currentUser)
    : IRequestHandler<GetBulkImportOptionsQuery, Result<BulkImportOptionsResponse>>
{
    public async Task<Result<BulkImportOptionsResponse>> Handle(GetBulkImportOptionsQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportOptionsResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var data = (await runs.LoadAsync(opened.Value!, ct)).Reference;
        static BulkImportOption Choice(BulkImportChoice c) => new(c.Value, c.Name, null, null, false, null, null);
        return Result<BulkImportOptionsResponse>.Success(new BulkImportOptionsResponse(
            data.Departments.Select(d => new BulkImportOption(d.Ref, d.Name, d.Code, null, d.Staged, null, null)).ToList(),
            data.Positions.Select(p => new BulkImportOption(p.Ref, p.Name, p.Code, p.DepartmentRef, p.Staged, p.Capacity - p.Occupied, p.Capacity)).ToList(),
            data.WorkModes.Select(Choice).ToList(), data.EmploymentTypes.Select(Choice).ToList(),
            data.Checklists.Select(c => new BulkImportOption(
                c.Id.ToString(), c.Name, null, (c.PositionId ?? c.DepartmentId)?.ToString(), false, null, null)).ToList(),
            [new("male", "Male", null, null, false, null, null), new("female", "Female", null, null, false, null, null), new("other", "Other", null, null, false, null, null)],
            currentUser.HasPermission(PermissionCatalog.Org.Manage)));
    }
}

/// <summary>People who can be a reporting manager: colleagues, and new people of the same import.</summary>
public sealed record SearchBulkImportManagersQuery(Guid RunId, string? Search) : IRequest<Result<IReadOnlyList<BulkImportOption>>>;

public sealed class SearchBulkImportManagersQueryHandler(BulkImportRunService runs)
    : IRequestHandler<SearchBulkImportManagersQuery, Result<IReadOnlyList<BulkImportOption>>>
{
    public async Task<Result<IReadOnlyList<BulkImportOption>>> Handle(SearchBulkImportManagersQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<IReadOnlyList<BulkImportOption>>.Failure(opened.Error!, opened.StatusCode ?? 400);
        var state = await runs.LoadAsync(opened.Value!, ct);
        var positions = state.Reference.Positions.ToDictionary(p => p.Ref, p => p.Name);
        var people = state.Candidates.Where(c => c.Existing is null && c.Record.OnboardedAt is null)
            .Select(c => new BulkImportOption(BulkImportRef.Record(c.Record.Id), c.Name, c.Record.WorkEmail, null, true, null, null))
            .Concat(state.Reference.Employees.Where(e => e.LegalEntityId == state.Run.LegalEntityId && !e.HasLeft).Select(e => new BulkImportOption(
                e.Id.ToString(), e.FullName, e.PositionId is { } p && positions.TryGetValue(p.ToString(), out var title) ? $"{title} · {e.Email}" : e.Email,
                null, false, null, null)));
        if (request.Search?.Trim() is { Length: > 0 } search)
            people = people.Where(p => p.Label.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.Detail?.Contains(search, StringComparison.OrdinalIgnoreCase) == true);
        return Result<IReadOnlyList<BulkImportOption>>.Success(people.OrderBy(p => p.Label, StringComparer.OrdinalIgnoreCase).Take(30).ToList());
    }
}

/// <summary>Who would report to whom after confirming: the people of this import, and the managers above them.</summary>
public sealed record GetBulkImportHierarchyQuery(Guid RunId) : IRequest<Result<BulkImportHierarchyResponse>>;

public sealed class GetBulkImportHierarchyQueryHandler(BulkImportRunService runs)
    : IRequestHandler<GetBulkImportHierarchyQuery, Result<BulkImportHierarchyResponse>>
{
    public async Task<Result<BulkImportHierarchyResponse>> Handle(GetBulkImportHierarchyQuery request, CancellationToken ct)
    {
        var opened = await runs.OpenAsync(request.RunId, ct);
        if (!opened.IsSuccess)
            return Result<BulkImportHierarchyResponse>.Failure(opened.Error!, opened.StatusCode ?? 400);
        return Result<BulkImportHierarchyResponse>.Success(Build(await runs.LoadAsync(opened.Value!, ct)));
    }

    public static BulkImportHierarchyResponse Build(BulkImportState state)
    {
        var data = state.Reference;
        var employees = data.Employees.ToDictionary(e => e.Id);
        var selection = BulkImportPlanner.Select(state);
        var creates = selection.Creates.ToDictionary(c => c.Record.Id);
        var updates = selection.Updates.ToDictionary(c => c.Existing!.Id);
        var inImport = state.Candidates.Where(c => c.Existing is not null && !c.Blocked).GroupBy(c => c.Existing!.Id).ToDictionary(g => g.Key, g => g.First());

        // A person's node id: record:{id} while they are only staged, the employee id once they exist.
        string? ManagerOf(string id)
        {
            string? manager;
            if (BulkImportRef.IsRecord(id, out var recordId))
                manager = creates[recordId].Value(Fields.ReportingManager);
            else
            {
                var employee = employees[Guid.Parse(id)];
                var approved = updates.TryGetValue(employee.Id, out var update)
                    ? state.ApprovedDifferences(update).FirstOrDefault(d => d.FieldKey == Fields.ReportingManager)?.ProposedValue : null;
                manager = approved ?? employee.ReportsToEmployeeId?.ToString();
            }
            return BulkImportRef.IsRecord(manager, out var managerRecord) ? creates.ContainsKey(managerRecord) ? manager : null
                : BulkImportRef.IsLive(manager, out var managerId) && employees.ContainsKey(managerId) ? manager : null;
        }

        var parents = new Dictionary<string, string?>();
        foreach (var start in creates.Keys.Select(BulkImportRef.Record).Concat(inImport.Keys.Select(id => id.ToString())))
            for (var id = start; id is not null && !parents.ContainsKey(id); id = parents[id])
                parents[id] = ManagerOf(id);
        BreakLoops(parents);

        string? PositionName(string? reference) => data.Positions.FirstOrDefault(p => p.Ref == reference)?.Name;
        string? DepartmentName(string? positionRef) => data.Positions.FirstOrDefault(p => p.Ref == positionRef) is { } position
            ? data.Departments.FirstOrDefault(d => d.Ref == position.DepartmentRef)?.Name : null;
        string NameOf(string id) => BulkImportRef.IsRecord(id, out var recordId) ? creates[recordId].Name : employees[Guid.Parse(id)].FullName;

        var nodes = parents.Select(pair =>
        {
            var managerName = pair.Value is null ? null : NameOf(pair.Value);
            if (BulkImportRef.IsRecord(pair.Key, out var recordId))
            {
                var person = creates[recordId];
                return new BulkImportHierarchyNode(
                    pair.Key, pair.Value, "new", recordId, null, person.Name, person.Values.GetValueOrDefault(Fields.Position)?.Display,
                    person.Values.GetValueOrDefault(Fields.Department)?.Display, person.Value(Fields.WorkEmail), managerName, 0, false);
            }
            var employee = employees[Guid.Parse(pair.Key)];
            var row = inImport.GetValueOrDefault(employee.Id);
            var approved = updates.TryGetValue(employee.Id, out var update) ? state.ApprovedDifferences(update) : [];
            var position = approved.FirstOrDefault(d => d.FieldKey == Fields.Position)?.ProposedValue ?? employee.PositionId?.ToString();
            return new BulkImportHierarchyNode(
                pair.Key, pair.Value, approved.Count > 0 ? "updated" : "existing", row?.Record.Id, employee.Id, employee.FullName,
                PositionName(position), DepartmentName(position), employee.Email, managerName,
                approved.Count > 0 ? approved.Count : row?.Differences.Count(d => d.CanApply) ?? 0,
                row is not null && row.Differences.Any(d => BulkImportDecisions.NeedsReview(state.DecisionOf(row.Record.Id, d))));
        }).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return new BulkImportHierarchyResponse(
            nodes, creates.Count, updates.Count,
            // People who failed or waited are tried again by this confirmation, so they do not stay behind.
            state.Records.Count(r => BulkImportRunService.IsOutstanding(r) && !creates.ContainsKey(r.Id)),
            state.Records.Count(r => r.UpdateStatus == BulkOnboardingUpdateStatus.NeedsReview), state.Run.EditVersion);
    }

    /// <summary>Bad live data can hold a loop of managers. Its people must still be drawn, so one of them has no parent.</summary>
    private static void BreakLoops(Dictionary<string, string?> parents)
    {
        foreach (var start in parents.Keys.ToList())
        {
            var seen = new HashSet<string>();
            for (var id = start; id is not null; id = parents[id])
            {
                if (seen.Add(id))
                    continue;
                parents[id] = null;
                break;
            }
        }
    }
}
