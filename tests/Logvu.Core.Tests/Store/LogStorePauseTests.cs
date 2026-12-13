using System.Collections.Concurrent;
using System.Text;
using Logvu.Core.Config;
using Logvu.Core.Store;
using Logvu.Core.Tests.Config;
using static Logvu.Core.Tests.Store.StoreFixtures;

namespace Logvu.Core.Tests.Store;

/// <summary>
/// The pause of the store over real files: a paused worker reads, rescans and publishes nothing, a resume rescans at once, and a dispose
/// works while paused. Every wait is bounded. The collection keeps these timing-sensitive tests from running beside each other.
/// </summary>
[Collection("LogStore timing")]
public sealed class LogStorePauseTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 18, 10, 0, 0, TimeSpan.Zero);

    // How long a test waits to see that nothing happens. Long enough for several tail passes at the test's interval.
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(400);

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task A_store_paused_before_it_starts_waits_for_its_first_run_until_it_is_resumed()
    {
        using var dir = new ConfigTestDirectory();
        dir.Write("SheetKraft.log", Events(T0, "live", 3));
        var updates = new ConcurrentQueue<StoreUpdate>();
        await using LogStore store = Create(dir, updates);

        store.Pause();
        store.Start();
        await Task.Delay(Quiet);

        Assert.Empty(updates);
        Assert.Equal(0, store.RescanCount);

        store.Resume();
        await WaitUntil(() => updates.Any(update => update.Batch.Initial), "the initial update");
        Assert.True(store.RescanCount > 0);
    }

    [Fact]
    public async Task While_paused_nothing_is_read_or_published_and_a_resume_rescans_and_delivers_what_was_appended()
    {
        using var dir = new ConfigTestDirectory();
        dir.Write("SheetKraft.log", Events(T0, "live", 3));
        var updates = new ConcurrentQueue<StoreUpdate>();
        await using LogStore store = Create(dir, updates);
        store.Start();
        await WaitUntil(() => updates.Any(update => update.Batch.Initial), "the initial update");

        store.Pause();
        int published = updates.Count;
        int rescans = store.RescanCount;
        CatalogSnapshot before = store.Snapshot;
        AppendText(dir, "SheetKraft.log", Line(T0.AddMinutes(1), "INFO", "appended while paused"));
        await Task.Delay(Quiet);

        Assert.Equal(published, updates.Count);
        Assert.Equal(rescans, store.RescanCount);
        Assert.Same(before, store.Snapshot);

        store.Resume();
        await WaitUntil(() => updates.Skip(published).Any(update => update.Batch.Added.Any(row => row.Preview.Contains("appended while paused", StringComparison.Ordinal))), "the appended event");
        Assert.True(store.RescanCount > rescans);
    }

    [Fact]
    public async Task Watcher_events_while_paused_are_only_recorded_and_the_resume_reads_the_new_file()
    {
        using var dir = new ConfigTestDirectory();
        dir.Write("SheetKraft.log", Events(T0, "live", 3));
        var updates = new ConcurrentQueue<StoreUpdate>();
        await using LogStore store = Create(dir, updates);
        store.Start();
        await WaitUntil(() => updates.Any(update => update.Batch.Initial), "the initial update");

        store.Pause();
        int published = updates.Count;
        int rescans = store.RescanCount;
        dir.Write("SheetKraft1.log", Events(T0.AddHours(-1), "older", 2));
        await Task.Delay(Quiet);

        Assert.Equal(published, updates.Count);
        Assert.Equal(rescans, store.RescanCount);

        store.Resume();
        await WaitUntil(() => store.RescanCount > rescans, "the rescan after the resume");
        await WaitUntil(() => updates.Skip(published).Any(update => update.Batch.Added.Any(row => row.Preview.Contains("older", StringComparison.Ordinal))), "the event of the new file");
    }

    [Fact]
    public async Task Pause_and_resume_are_idempotent_and_a_resume_that_is_not_paused_does_nothing()
    {
        using var dir = new ConfigTestDirectory();
        dir.Write("SheetKraft.log", Events(T0, "live", 3));
        var updates = new ConcurrentQueue<StoreUpdate>();
        await using LogStore store = Create(dir, updates);
        store.Start();
        await WaitUntil(() => updates.Any(update => update.Batch.Initial), "the initial update");

        int rescans = store.RescanCount;
        store.Resume();
        await Task.Delay(Quiet);
        Assert.Equal(rescans, store.RescanCount);

        store.Pause();
        store.Pause();
        store.Resume();
        store.Resume();
        await WaitUntil(() => store.RescanCount > rescans, "the rescan after the resume");

        int after = store.RescanCount;
        await Task.Delay(Quiet);
        Assert.Equal(after, store.RescanCount);
    }

    [Fact]
    public async Task A_store_that_is_disposed_while_paused_stops()
    {
        using var dir = new ConfigTestDirectory();
        dir.Write("SheetKraft.log", Events(T0, "live", 3));
        var updates = new ConcurrentQueue<StoreUpdate>();
        LogStore store = Create(dir, updates);
        store.Start();
        await WaitUntil(() => updates.Any(update => update.Batch.Initial), "the initial update");
        store.Pause();

        await store.DisposeAsync().AsTask().WaitAsync(Bound);

        // Pause and resume are no longer anything for a disposed store.
        store.Pause();
        store.Resume();
        Assert.Equal(1, updates.Count(update => update.Batch.Initial));
    }

    [Fact]
    public async Task A_store_paused_before_it_starts_can_be_disposed_without_running_at_all()
    {
        using var dir = new ConfigTestDirectory();
        dir.Write("SheetKraft.log", Events(T0, "live", 3));
        var updates = new ConcurrentQueue<StoreUpdate>();
        LogStore store = Create(dir, updates);
        store.Pause();
        store.Start();

        await store.DisposeAsync().AsTask().WaitAsync(Bound);

        Assert.Empty(updates);
        Assert.Equal(0, store.RescanCount);
    }

    private static LogStore Create(ConfigTestDirectory dir, ConcurrentQueue<StoreUpdate> updates)
    {
        LogvuConfig config = StoreTestConfig.Create(dir, activeFile: "SheetKraft.log");
        var store = new LogStore(config)
        {
            TailInterval = TimeSpan.FromMilliseconds(20),

            // Long, so that only a watcher event, a resume or the first run rescans.
            RescanInterval = TimeSpan.FromHours(1),
            CoalesceDelay = TimeSpan.FromMilliseconds(20),
        };
        store.Updated += updates.Enqueue;
        return store;
    }

    private static void AppendText(ConfigTestDirectory dir, string name, string text) =>
        File.AppendAllText(dir.Full(name), text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private static async Task WaitUntil(Func<bool> condition, string because)
    {
        DateTime deadline = DateTime.UtcNow + Bound;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting for {because}.");
            }

            await Task.Delay(10);
        }
    }
}
