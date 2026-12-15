using System.Text.RegularExpressions;
using Xunit;

namespace ONEVO.Tests.Architecture;

/// <summary>
/// Improvements task 40b (DEC-168): row ids come from SequentialGuid.NewId(), so new rows land at the end of a table
/// clustered on its id. Guid.NewGuid() stays right for tokens, codes and correlation ids, which must not be
/// predictable; this rule only covers assignments to a property named Id.
/// </summary>
public sealed partial class SequentialIdArchitectureTests
{
    [Fact]
    public void Row_ids_are_not_random_guids()
    {
        var sourceRoot = FindRepositoryPath("src");
        var offenders = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (path, line, number: index + 1))
                .Where(entry => RandomRowId().IsMatch(entry.line)))
            .Select(entry => $"{Path.GetRelativePath(sourceRoot, entry.path)}:{entry.number}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "Use SequentialGuid.NewId() for row ids (task 40b):" + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    // A row id made first and assigned later ("var employeeId = Guid.NewGuid();"). Names that are not row ids
    // stay random: a notification event id shared by every recipient, a batch id stored on each row of a batch.
    private static readonly string[] NonRowIdVariables = ["eventId", "batchId"];

    [Fact]
    public void Row_ids_held_in_a_variable_or_written_by_raw_SQL_are_not_random_guids()
    {
        var sourceRoot = FindRepositoryPath("src");
        var offenders = Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}Migrations{Path.DirectorySeparatorChar}"))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => File.ReadLines(path)
                .Select((line, index) => (path, line, number: index + 1))
                .Where(entry => RawSqlRandomId().IsMatch(entry.line)
                    || RandomIdVariable().Match(entry.line) is { Success: true } match
                       && !NonRowIdVariables.Contains(match.Groups["name"].Value)))
            .Select(entry => $"{Path.GetRelativePath(sourceRoot, entry.path)}:{entry.number}")
            .ToList();

        Assert.True(offenders.Count == 0,
            "Use SequentialGuid.NewId() for row ids (task 40b), or add a name that is not a row id to NonRowIdVariables:"
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    // "Id = Guid.NewGuid()" in an initializer or assignment, or a "Guid Id { get; set; } = Guid.NewGuid();" default.
    [GeneratedRegex(@"(\bId\s*=\s*Guid\.NewGuid\(\))|(Guid\s+Id\s*\{[^}]*\}\s*=\s*Guid\.NewGuid\(\))")]
    private static partial Regex RandomRowId();

    // "var newId = Guid.NewGuid();" or "Guid requestId = Guid.NewGuid();".
    [GeneratedRegex(@"\b(var|Guid)\s+(?<name>\w*(Id|id))\s*=\s*Guid\.NewGuid\(\)\s*;")]
    private static partial Regex RandomIdVariable();

    // An interpolated SQL value "{Guid.NewGuid()}", as in "VALUES ({Guid.NewGuid()}, ...)".
    [GeneratedRegex(@"\{Guid\.NewGuid\(\)\}")]
    private static partial Regex RawSqlRandomId();

    private static string FindRepositoryPath(params string[] segments)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "ONEVO.Api")))
                return Path.Combine([directory.FullName, .. segments]);

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
