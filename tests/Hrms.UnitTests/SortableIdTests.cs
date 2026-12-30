using System.Data.SqlTypes;
using Hrms.Platform;

namespace Hrms.UnitTests;

public class SortableIdTests
{
    [Fact]
    public void Ids_sort_by_age_here_and_in_the_database()
    {
        var ids = Enumerable.Range(0, 5000).Select(_ => SortableId.Next()).ToList();
        Assert.Equal(ids, ids.Order());
        Assert.Equal(ids, ids.OrderBy(id => new SqlGuid(id)));
        Assert.InRange(Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Convert.ToInt64(ids[^1].ToString("N")[..12], 16)), 0, 5000);
    }

    [Fact]
    public async Task Ids_made_at_the_same_time_differ()
    {
        var made = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Enumerable.Range(0, 5000).Select(_ => SortableId.Next()).ToList())));
        Assert.Equal(40_000, made.SelectMany(x => x).Distinct().Count());
    }
}
