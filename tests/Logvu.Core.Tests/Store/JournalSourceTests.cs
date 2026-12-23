using Logvu.Core.Filter;
using Logvu.Core.Parsing;
using Logvu.Core.Store;
using Shared.Core;

namespace Logvu.Core.Tests.Store;

public sealed class JournalSourceTests
{
    [Fact]
    public async Task ParsesNativeJournalAndRetainsDetails()
    {
        var source = new JournalSource("system", 3);
        var row = Assert.Single(source.AppendBatch(["{\"__REALTIME_TIMESTAMP\":\"1700000000000000\",\"PRIORITY\":\"3\",\"MESSAGE\":\"hello\\nworld\\u001b[31m\",\"__CURSOR\":\"s=1\"}"]));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), row.Time);
        Assert.Equal(LogLevel.Error, row.Level);
        Assert.Equal("hello", row.Preview);
        var detail = Assert.IsType<EventDetail.Loaded>(await source.ReadDetailAsync(row.Key, default));
        Assert.Equal("hello\nworld [31m", detail.Event.Message);
        Assert.Equal("s=1", detail.Event.Json!.Value.GetProperty("__CURSOR").GetString());
    }

    [Fact]
    public async Task BoundedRetentionDeduplicatesCursorsAndHandlesMalformedInput()
    {
        var source = new JournalSource("journal", 2);
        var first = Assert.Single(source.AppendBatch(["{\"__CURSOR\":\"one\",\"MESSAGE\":\"first\"}"]));
        Assert.Empty(source.AppendBatch(["{\"__CURSOR\":\"one\",\"MESSAGE\":\"retry\"}"]));
        source.AppendBatch(["not json", "{\"__CURSOR\":\"two\",\"MESSAGE\":\"last\"}"]);
        var page = await source.ReadNewestAsync(5, null, null, default);
        Assert.Equal(2, page.Rows.Count);
        Assert.True(page.Rows[0].IsRaw);
        Assert.IsType<EventDetail.Unavailable>(await source.ReadDetailAsync(first.Key, default));
        Assert.Single(source.AppendBatch(["{\"__CURSOR\":\"one\",\"MESSAGE\":\"again\"}"]));
    }

    [Fact]
    public async Task PrependsNearestEntriesInOrderAndDeduplicatesAtCapacity()
    {
        var source = new JournalSource("journal", 3);
        source.AppendBatch(["{\"__CURSOR\":\"c\",\"MESSAGE\":\"c\"}"]);
        var rows = source.PrependBatch([
            "{\"__CURSOR\":\"a\",\"MESSAGE\":\"a\"}",
            "{\"__CURSOR\":\"b\",\"MESSAGE\":\"b\"}",
            "{\"__CURSOR\":\"c\",\"MESSAGE\":\"duplicate\"}"]);
        Assert.Equal(new[] { "a", "b" }, rows.Select(r => r.Preview));
        Assert.Equal(new[] { "a", "b", "c" }, (await source.ReadNewestAsync(5, null, null, default)).Rows.Select(r => r.Preview));
        Assert.Empty(source.PrependBatch(["{\"__CURSOR\":\"z\"}"]));
        source.AppendBatch(["{\"__CURSOR\":\"d\",\"MESSAGE\":\"d\"}"]);
        Assert.Equal(new[] { "b", "c", "d" }, (await source.ReadNewestAsync(5, null, null, default)).Rows.Select(r => r.Preview));
    }

    [Fact]
    public async Task PagesFiltersAndSearchesInTimelineOrder()
    {
        var source = new JournalSource("journal");
        var rows = source.AppendBatch(["{\"PRIORITY\":\"6\",\"MESSAGE\":\"alpha\"}", "{\"PRIORITY\":\"3\",\"MESSAGE\":\"beta\"}", "{\"PRIORITY\":\"4\",\"MESSAGE\":\"gamma\"}"]);
        var filter = new EventFilter(new FilterSpec(MinLevel: LogLevel.Warn));
        var newest = await source.ReadNewestAsync(5, filter, null, default);
        Assert.Equal(new[] { rows[1], rows[2] }, newest.Rows);
        var older = await source.ReadOlderAsync(rows[2].Key, 1, null, null, default);
        Assert.Equal(rows[1], Assert.Single(older.Rows));
        var newer = await source.ReadNewerAsync(rows[0].Key, 1, null, null, default);
        Assert.Equal(rows[1], Assert.Single(newer.Rows));
        var pattern = SearchPattern.Create(new SearchQuery("beta", false, false, false), out _)!;
        var found = await source.FindAsync(rows[2].Key, SearchDirection.Older, pattern, null, null, default);
        Assert.Equal(rows[1], found.Row);
    }
}
