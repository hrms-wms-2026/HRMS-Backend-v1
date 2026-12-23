using System.Text.RegularExpressions;
using Xunit;

namespace ONEVO.Tests.Architecture;

/// <summary>
/// SEC-00 finding 1a (DEC-266). The app login may set SESSION_CONTEXT, so one SQL injection could switch a
/// connection to 'admin' mode and read every tenant. These tests keep the injection surface reviewed: raw-SQL
/// APIs that take a plain string, and every call of sp_set_session_context, may appear only in the files listed
/// here (migrations excluded). The interpolated APIs (FromSql, SqlQuery, ExecuteSql, *Interpolated) turn every
/// hole into a parameter and are not listed. To add a file, review its SQL for string-built text first and give
/// the reason next to its entry.
/// </summary>
public sealed class RawSqlSurfaceArchitectureTests
{
    // Reviewed 2026-12-15 (SEC-00 report, "Current defence").
    private static readonly HashSet<string> RawSqlFiles = new(StringComparer.Ordinal)
    {
        // Constant text, the key hash is a {0} parameter.
        "src/ONEVO.Infrastructure/Persistence/Repositories/Auth/Login/EfBaseLoginCandidateRepository.cs",
        "src/ONEVO.Infrastructure/Persistence/Repositories/Auth/Login/EfGoogleLoginCandidateRepository.cs",
        // Constant text that clears the session lookup key.
        "src/ONEVO.Infrastructure/Persistence/Repositories/Auth/Login/EfSessionRepository.cs",
        // Built text, but only parameter names (@taskN): every value is a SqlParameter.
        "src/ONEVO.Infrastructure/Persistence/Repositories/WorkManagement/Meetings/EfMeetingOccurrenceWriter.cs",
    };

    private static readonly HashSet<string> SessionContextFiles = new(StringComparer.Ordinal)
    {
        // Writes the tenant id and mode for every connection.
        "src/ONEVO.Infrastructure/Persistence/Interceptors/TenantRlsInterceptor.cs",
        // Sets and clears app.session_lookup_key_hash around one lookup.
        "src/ONEVO.Infrastructure/Persistence/Repositories/Auth/Login/EfSessionRepository.cs",
    };

    private static readonly Regex RawSqlCall = new(@"\b(ExecuteSqlRaw|ExecuteSqlRawAsync|SqlQueryRaw|FromSqlRaw)\b");
    private static readonly Regex SessionContextCall = new(@"sp_set_session_context", RegexOptions.IgnoreCase);

    [Fact]
    public void RawSqlApis_AreUsedOnlyInReviewedFiles()
    {
        var offending = FilesMatching(RawSqlCall).Where(file => !RawSqlFiles.Contains(file)).ToList();

        Assert.True(
            offending.Count == 0,
            "Raw SQL that takes a plain string is used outside the reviewed files. Use FromSql/SqlQuery/ExecuteSql "
                + "(interpolated, parameterised), or review the SQL and add the file to RawSqlFiles: "
                + string.Join(", ", offending));
    }

    [Fact]
    public void SessionContext_IsSetOnlyByTheInterceptorAndSessionLookup()
    {
        var offending = FilesMatching(SessionContextCall).Where(file => !SessionContextFiles.Contains(file)).ToList();

        Assert.True(
            offending.Count == 0,
            "sp_set_session_context is called outside TenantRlsInterceptor and EfSessionRepository. The tenant "
                + "context mode must only change through the interceptor: " + string.Join(", ", offending));
    }

    [Fact]
    public void ReviewedFileLists_PointAtExistingFiles()
    {
        var root = FindRepositoryRoot();
        var missing = RawSqlFiles.Concat(SessionContextFiles)
            .Where(file => !File.Exists(Path.Combine(root, file)))
            .ToList();

        Assert.True(missing.Count == 0, "Remove entries for files that no longer exist: " + string.Join(", ", missing));
    }

    private static List<string> FilesMatching(Regex pattern)
    {
        var root = FindRepositoryRoot();
        var src = Path.Combine(root, "src");
        return Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(file => !file.Contains("/Migrations/", StringComparison.Ordinal)
                && !file.Contains("/bin/", StringComparison.Ordinal)
                && !file.Contains("/obj/", StringComparison.Ordinal))
            .Where(file => pattern.IsMatch(File.ReadAllText(Path.Combine(root, file))))
            .OrderBy(file => file, StringComparer.Ordinal)
            .ToList();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "src", "ONEVO.Infrastructure")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find the repository root (src/ONEVO.Infrastructure).");
    }
}
