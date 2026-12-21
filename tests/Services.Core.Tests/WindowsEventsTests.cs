using System.Text.Json;
using System.Threading.Channels;
using Services.Core;

public class WindowsEventsTests
{
    private static string Xml(long id, int eventId = 7040, string key = "BITS", string provider = "Service Control Manager") =>
        $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='{provider}'/><EventID>{eventId}</EventID><Level>4</Level><TimeCreated SystemTime='2026-12-21T16:16:04Z'/><EventRecordID>{id}</EventRecordID><Channel>System</Channel></System><EventData><Data Name='param1'>Some display name</Data><Data Name='param4'>{key}</Data></EventData></Event>";

    [Fact]
    public void MatchOnlyVerifiedStructuredIdentity()
    {
        Assert.True(WindowsEventFields.Matches(Xml(1), "bits"));
        Assert.False(WindowsEventFields.Matches(Xml(1, key: "other"), "BITS"));
        Assert.False(WindowsEventFields.Matches(Xml(1, eventId: 7045), "BITS"));
        Assert.False(WindowsEventFields.Matches(Xml(1, provider: "Other"), "BITS"));
        Assert.True(WindowsEventFields.Matches(Xml(1, 7011).Replace("param4", "param2"), "BITS"));
        Assert.False(WindowsEventFields.Matches(Xml(1, 7011), "BITS"));
        string binary = Xml(2, 7031).Replace("</EventData>", "<Binary>42004900540053000000</Binary></EventData>");
        Assert.True(WindowsEventFields.Matches(binary, "BITS"));
        Assert.False(WindowsEventFields.Matches(binary.Replace("42004900540053000000", "xyz"), "BITS"));
    }

    [Fact]
    public async Task InitialPageAndOlderAreOrderedAndDoNotOverlap()
    {
        var reader = new FakeReader(Enumerable.Range(1, 1001).Select(i => new WindowsEventRecord(i, Xml(i), i == 1001 ? null : "line one\nline two")).ToList());
        var events = new WindowsEvents("BITS", reader);
        var channel = Channel.CreateUnbounded<string>();
        using var cancel = new CancellationTokenSource();
        Task<ServiceResult> following = events.FollowAsync(channel.Writer, cancel.Token);
        var initial = new List<string>();
        for (int i = 0; i < 500; i++) initial.Add(await channel.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        using var first = JsonDocument.Parse(initial[0]);
        using var last = JsonDocument.Parse(initial[^1]);
        Assert.Equal(502, first.RootElement.GetProperty("RECORD_ID").GetInt32());
        Assert.Equal(1001, last.RootElement.GetProperty("RECORD_ID").GetInt32());
        Assert.Contains("message unavailable", last.RootElement.GetProperty("MESSAGE").GetString());
        var older = await events.OlderAsync(first.RootElement.GetProperty("__CURSOR").GetString()!, CancellationToken.None);
        Assert.Equal(500, older.Count);
        using var oldest = JsonDocument.Parse(older[0]);
        using var newest = JsonDocument.Parse(older[^1]);
        Assert.Equal(2, oldest.RootElement.GetProperty("RECORD_ID").GetInt32());
        Assert.Equal(501, newest.RootElement.GetProperty("RECORD_ID").GetInt32());
        Assert.Equal("line one\nline two", oldest.RootElement.GetProperty("MESSAGE").GetString());
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => following);
        Assert.Equal(0, reader.OpenReaders);
    }

    [Fact]
    public async Task DetectsClearedLogAndStops()
    {
        var reader = new FakeReader([new(5, Xml(5), "before")]);
        var events = new WindowsEvents("BITS", reader);
        var channel = Channel.CreateUnbounded<string>();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Task<ServiceResult> follow = events.FollowAsync(channel.Writer, cancel.Token);
        string line = await channel.Reader.ReadAsync(cancel.Token);
        using var original = JsonDocument.Parse(line);
        string cursor = original.RootElement.GetProperty("__CURSOR").GetString()!;
        reader.Records.Clear();
        reader.Records.Add(new(5, Xml(5, key: "other"), "after"));
        ServiceResult result = await follow;
        Assert.Equal(Outcome.Error, result.Outcome);
        Assert.Contains("cleared", result.Message);
        Assert.Equal(0, reader.OpenReaders);
        await Assert.ThrowsAsync<InvalidOperationException>(() => events.OlderAsync(cursor, CancellationToken.None));
        var reopened = new WindowsEvents("BITS", reader);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.OlderAsync(cursor, CancellationToken.None));
    }

    [Fact]
    public async Task HistoryTransitionsToLiveWithoutDuplicates()
    {
        var reader = new FakeReader([new(1, Xml(1), "one")]);
        var events = new WindowsEvents("BITS", reader);
        var channel = Channel.CreateUnbounded<string>();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var follow = events.FollowAsync(channel.Writer, cancel.Token);
        using var initial = JsonDocument.Parse(await channel.Reader.ReadAsync(cancel.Token));
        reader.Records.Add(new(2, Xml(2), "two"));
        using var live = JsonDocument.Parse(await channel.Reader.ReadAsync(cancel.Token));
        Assert.Equal(1, initial.RootElement.GetProperty("RECORD_ID").GetInt32());
        Assert.Equal(2, live.RootElement.GetProperty("RECORD_ID").GetInt32());
        Assert.False(channel.Reader.TryRead(out _));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follow);
    }

    [Fact]
    public async Task WindowsBitsReadOnlySmoke()
    {
        if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("CMDR_WINDOWS_EVENTS_SMOKE") != "1") return;
        var events = new WindowsEvents("BITS");
        var channel = Channel.CreateUnbounded<string>();
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var follow = events.FollowAsync(channel.Writer, cancel.Token);
        string line = await channel.Reader.ReadAsync(cancel.Token);
        using var json = JsonDocument.Parse(line);
        Assert.Equal("System", json.RootElement.GetProperty("CHANNEL").GetString());
        Assert.Equal("BITS", json.RootElement.GetProperty("SERVICE").GetString());
        var older = await events.OlderAsync(json.RootElement.GetProperty("__CURSOR").GetString()!, cancel.Token);
        Assert.All(older, row =>
        {
            using var item = JsonDocument.Parse(row);
            Assert.True(item.RootElement.GetProperty("RECORD_ID").GetInt64() < json.RootElement.GetProperty("RECORD_ID").GetInt64());
        });
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => follow);
    }

    private sealed class FakeReader(List<WindowsEventRecord> records) : IWindowsEventReader
    {
        public List<WindowsEventRecord> Records { get; } = records;
        public int OpenReaders;
        public IEnumerable<WindowsEventRecord> Read(long? after, long? through, bool reverse, string? unit, CancellationToken ct)
        {
            Interlocked.Increment(ref OpenReaders);
            try
            {
                var snapshot = Records.Where(x => (!after.HasValue || x.Id > after) && (!through.HasValue || x.Id <= through)).OrderBy(x => x.Id).ToArray();
                foreach (var record in reverse ? snapshot.Reverse() : snapshot)
                {
                    ct.ThrowIfCancellationRequested();
                    if (unit == null || WindowsEventFields.Matches(record.Xml, unit)) yield return record;
                }
            }
            finally { Interlocked.Decrement(ref OpenReaders); }
        }
    }
}
