namespace ONEVO.Application.Features.CoreHr.BulkOnboarding.Helpers;

/// <summary>Counts in the sentences of an import's history.</summary>
public static class BulkImportSummary
{
    public static string Count(int count, string noun) => $"{count} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>"Onboarded 2 employees and updated 1 employee": only what happened, or null when nothing did.</summary>
    public static string? Sentence(params (string Verb, int Count, string Noun)[] parts)
    {
        var done = parts.Where(p => p.Count > 0)
            .Select(p => $"{p.Verb} {Count(p.Count, p.Noun)}".TrimStart())
            .ToList();
        if (done.Count == 0) return null;
        var text = done.Count == 1 ? done[0] : $"{string.Join(", ", done.SkipLast(1))} and {done[^1]}";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }
}
