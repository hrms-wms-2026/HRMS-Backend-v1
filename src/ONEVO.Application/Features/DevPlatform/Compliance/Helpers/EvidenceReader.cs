using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Compliance.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.Compliance.Helpers;

/// <summary>The checks and page limits that the evidence lists and their exports share.</summary>
internal static class EvidenceReader
{
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;

    public static async Task<Result<EvidencePage<TRow>>> ReadAsync<TRow>(
        DateTimeOffset? from,
        DateTimeOffset? to,
        string? search,
        int page,
        int pageSize,
        int maxPageSize,
        Func<int, int, Task<(IReadOnlyList<TRow> Items, int Total)>> list)
    {
        if (from is { } start && to is { } end && start > end)
            return Result<EvidencePage<TRow>>.Failure("'from' must be on or before 'to'.");
        if (search?.Length > MaxSearchLength)
            return Result<EvidencePage<TRow>>.Failure($"'search' can have at most {MaxSearchLength} characters.");

        pageSize = Math.Clamp(pageSize, 1, maxPageSize);
        // The upper bound keeps the row offset inside an int.
        page = Math.Clamp(page, 1, int.MaxValue / pageSize);

        var (items, total) = await list(page, pageSize);
        return Result<EvidencePage<TRow>>.Success(new EvidencePage<TRow>(items, total, page, pageSize));
    }

    public static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
