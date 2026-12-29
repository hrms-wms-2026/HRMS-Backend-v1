using System.Text.RegularExpressions;

namespace ONEVO.Tests.Architecture;

/// <summary>
/// An employee's working hours can be overridden per employee (employee_work_schedules), so code that needs someone's
/// start, end, break or working days must go through the schedule resolver (EffectiveWorkSchedule /
/// AttendanceScheduleResolver), never read the Legal Entity's fields directly. Only the files that own those fields
/// (settings, mapping, seeding, persistence) and the resolver itself may touch them.
/// </summary>
public sealed partial class LegalEntityScheduleReadArchitectureTests
{
    private static readonly string[] AllowedFileNames =
    [
        "AttendanceScheduleResolver.cs",
        "EffectiveWorkSchedule.cs",
        "LegalEntityMapper.cs",
        "LegalEntityGeneralSettingsResponse.cs",
        "LegalEntityConfiguration.cs",
    ];

    private static readonly string[] AllowedFileNamePrefixes =
    [
        "UpdateLegalEntityGeneralSettings",
        "BackfillLegalEntityOfficeDefaults",
    ];

    [GeneratedRegex(@"\.(WorkStartTime|WorkEndTime|BreakDurationMinutes|StandardWorkingDays)\b")]
    private static partial Regex ScheduleFieldRead();

    [Fact]
    public void OnlyAllowedFilesReadLegalEntityScheduleFields()
    {
        var root = FindRepositoryPath();
        var offenders = new[] { Path.Combine(root, "src", "ONEVO.Application"), Path.Combine(root, "src", "ONEVO.Infrastructure") }
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Contains("Migrations"))
            .Where(path => !IsAllowed(Path.GetFileName(path)))
            .Where(path =>
            {
                var source = File.ReadAllText(path);
                return source.Contains("LegalEntity", StringComparison.Ordinal) && ScheduleFieldRead().IsMatch(source);
            })
            .Select(path => Path.GetRelativePath(root, path))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(offenders.Count == 0,
            "Read the employee's schedule through EffectiveWorkSchedule / AttendanceScheduleResolver instead of the "
            + "Legal Entity's hours in: " + string.Join(", ", offenders));
    }

    private static bool IsAllowed(string fileName) =>
        AllowedFileNames.Contains(fileName, StringComparer.Ordinal)
        || AllowedFileNamePrefixes.Any(prefix => fileName.StartsWith(prefix, StringComparison.Ordinal))
        || fileName.Contains("Seeder", StringComparison.Ordinal);

    private static string FindRepositoryPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "ONEVO.Api")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
