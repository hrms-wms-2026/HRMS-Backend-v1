using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Rls;
using Xunit;

namespace ONEVO.Tests.Architecture;

/// <summary>
/// Every table in RlsTableRegistry has exactly one tenant-isolation policy once all migrations have run in order, and it
/// is the registry's. A migration may replace a policy only by dropping it first. The baseline
/// (20261108000000_AddRowLevelSecurity) covers the tables that existed then; a table added later creates its own policy
/// in the migration that creates the table. If the baseline also saw it, a fresh database would try to put a policy on
/// a table that does not exist yet (meeting_delegates, 2026-11-10).
/// </summary>
public sealed class RlsMigrationPolicyArchitectureTests
{
    private static readonly IReadOnlyList<(string Migration, string Sql)> UpSql = typeof(ApplicationDbContext).Assembly
        .GetTypes()
        .Where(t => typeof(Migration).IsAssignableFrom(t) && !t.IsAbstract)
        .OrderBy(t => t.GetCustomAttribute<MigrationAttribute>()!.Id, StringComparer.Ordinal)
        .SelectMany(t =>
        {
            var migration = (Migration)Activator.CreateInstance(t)!;
            return migration.UpOperations.OfType<SqlOperation>().Select(op => (t.Name, op.Sql));
        })
        .ToList();

    [Fact]
    public void EveryRlsTable_EndsWithExactlyTheRegistryPolicy()
    {
        var wrong = RlsTableRegistry.Tables
            .Select(t => (Table: t.Key, Problem: Replay(t.Key, t.Value)))
            .Where(x => x.Problem is not null)
            .Select(x => $"{x.Table}: {x.Problem}")
            .ToList();

        Assert.True(wrong.Count == 0, "Policies that do not end as the registry says: " + string.Join("; ", wrong));
    }

    /// <summary>Runs the table's policy statements in migration order, as a fresh database would. Null when every create
    /// finds no policy, every drop finds one, and the last one is <paramref name="expected"/>.</summary>
    private static string? Replay(string table, RlsPredicate expected)
    {
        var creates = Enum.GetValues<RlsPredicate>().Select(p => RlsSql.CreatePolicy(table, p)).ToHashSet(StringComparer.Ordinal);
        var drop = RlsSql.DropPolicy(table);
        string? current = null;
        foreach (var (migration, sql) in UpSql)
        {
            if (creates.Contains(sql))
            {
                if (current is not null)
                    return $"{migration} creates a second policy";
                current = sql;
            }
            else if (sql == drop)
            {
                if (current is null)
                    return $"{migration} drops a policy that does not exist";
                current = null;
            }
        }

        if (current is null)
            return "has no policy";
        return current == RlsSql.CreatePolicy(table, expected) ? null : $"ends with a policy other than {expected}";
    }

    [Fact]
    public void TheMeetingDelegatesPolicy_ComesFromItsOwnMigration()
    {
        var policy = RlsSql.CreatePolicy("meeting_delegates", RlsPredicate.Tenant);

        Assert.Equal(["AddMeetingDelegates"], UpSql.Where(u => u.Sql == policy).Select(u => u.Migration));
    }
}
