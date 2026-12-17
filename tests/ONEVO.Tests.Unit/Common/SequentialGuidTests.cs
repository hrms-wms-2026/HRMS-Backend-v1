using System.Data.SqlTypes;
using ONEVO.Domain.Common;
using Xunit;

namespace ONEVO.Tests.Unit.Common;

/// <summary>Improvements task 40b: ids from SequentialGuid sort in creation order the way SQL Server sorts
/// uniqueidentifier. SqlGuid compares with SQL Server's byte order (bytes 10-15, then 8-9, 6-7, 4-5, 0-3).</summary>
public sealed class SequentialGuidTests
{
    [Fact]
    public void Ids_sort_in_creation_order_on_SQL_Server()
    {
        var ids = Enumerable.Range(0, 10_000).Select(_ => SequentialGuid.NewId()).ToList();

        var sqlServerOrder = ids.OrderBy(id => new SqlGuid(id)).ToList();

        Assert.Equal(ids, sqlServerOrder);
    }

    [Fact]
    public void Ids_from_many_threads_are_unique()
    {
        var ids = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        Parallel.For(0, 20_000, _ => ids.Add(SequentialGuid.NewId()));

        Assert.Equal(20_000, ids.Distinct().Count());
    }

    [Fact]
    public void Version7_ids_are_not_ordered_on_SQL_Server()
    {
        // Why task 40b does not use Guid.CreateVersion7(): its time sits in the bytes SQL Server compares last.
        var start = DateTimeOffset.UtcNow;
        var ids = Enumerable.Range(0, 1_000).Select(i => Guid.CreateVersion7(start.AddMilliseconds(i))).ToList();

        Assert.NotEqual(ids, ids.OrderBy(id => new SqlGuid(id)).ToList());
    }
}
