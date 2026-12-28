using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Cleanup.Core.Safety;
using System.Collections.Concurrent;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>The scan as a whole: what it leaves alone, what it lists once, what it reports, and where it refuses to run.</summary>
public class ScanTests
{
    [Fact]
    public void A_full_scan_leaves_the_tree_byte_for_byte_and_time_for_time_unchanged()
    {
        using var world = new CleanupWorld();
        world.File("tmp/go-build123/a.o", 9000);
        world.File("tmp/worker-agent-logs-1/x.log", 300);
        world.File("home/.cache/go-build/ab/0123abcd-a", 700);
        world.File("projects/app/debug/app.dll", 4000);
        world.File("projects/app/TestResults/r.trx", 200);
        world.Make("tmp/tmpabcdefgh");
        world.File("tmp/tmpabcdefgh/.git/config", 10);
        List<string> before = world.Snapshot();

        CleanupScanResult result = CleanupScan.Run(world.ProjectsSettings(), world.Env(), new CleanupProgress(), CancellationToken.None);

        Assert.True(result.Categories.Sum(category => category.Items.Count) > 0);
        Assert.Equal(before, world.Snapshot());
    }

    [Fact]
    public void An_item_of_two_categories_or_inside_another_item_is_listed_once_in_the_first_category()
    {
        using var world = new CleanupWorld();
        string bundle = world.Make("home/.net/app/1.0");
        string results = world.Make("home/.net/app/1.0/TestResults");
        CleanupSettings settings = world.Settings($"{{ \"categories\": {{ \"testOutput\": {{ \"folders\": [\"{world.Home}/.net\"] }} }} }}");

        CleanupScanResult scan = CleanupScan.Run(settings, world.Env(), new CleanupProgress(), CancellationToken.None);

        CategoryResult bundles = scan.Categories.Single(category => category.Id == "dotnetBundles");
        CategoryResult testOutput = scan.Categories.Single(category => category.Id == "testOutput");
        Assert.True(ScanAssert.Listed(bundles, bundle));
        Assert.False(ScanAssert.Listed(testOutput, results));
        Assert.DoesNotContain(testOutput.Refused, item => item.Path == results);
    }

    [Fact]
    public void Items_are_listed_biggest_first()
    {
        using var world = new CleanupWorld();
        string small = world.File("tmp/worker-agent-logs-1/small.log", 100);
        string big = world.File("tmp/worker-agent-logs-1/big.log", 200_000);

        CategoryResult result = CleanupScan.Run(CleanupSettings.Default, world.Env(), new CleanupProgress(), CancellationToken.None)
            .Categories.Single(category => category.Id == "workerLogs");

        Assert.Equal(new[] { big, small }, result.Items.Select(item => item.Path).ToArray());
        Assert.True(result.Items[0].Size >= result.Items[1].Size);
    }

    [Fact]
    public void A_category_whose_folders_do_not_exist_says_so_and_is_empty()
    {
        using var world = new CleanupWorld();
        CleanupSettings settings = world.Settings($"{{ \"categories\": {{ \"testOutput\": {{ \"folders\": [\"{world.Root}/missing\"] }} }} }}");

        CategoryResult result = world.Scan(settings, "testOutput");

        Assert.Empty(result.Items);
        Assert.Equal($"None of its folders exists: {world.Root}/missing", result.Message);
    }

    [Fact]
    public void A_disabled_category_is_not_scanned_and_not_reported()
    {
        using var world = new CleanupWorld();
        world.Make("home/.npm/_cacache");
        CleanupSettings settings = world.Settings("{ \"categories\": { \"npmCache\": { \"enabled\": false } } }");

        CleanupScanResult result = CleanupScan.Run(settings, world.Env(), new CleanupProgress(), CancellationToken.None);

        // Every other category that exists on the scanned system, which not all of them do.
        string[] others = CleanupCategories.All
            .Where(category => category.Platforms.Contains(world.Platform.Kind) && category.Id != "npmCache")
            .Select(category => category.Id)
            .ToArray();
        Assert.NotEmpty(others);
        Assert.Equal(others, result.Categories.Select(category => category.Id));
    }

    [Fact]
    public void Progress_counts_the_categories_items_and_bytes_and_announces_each_category()
    {
        using var world = new CleanupWorld();
        world.File("tmp/worker-agent-logs-1/x.log", 5000);
        var progress = new CleanupProgress();
        var announced = new List<string>();
        progress.CategoryFinished += category => { lock (announced) { announced.Add(category.Id); } };

        CleanupScanResult result = CleanupScan.Run(CleanupSettings.Default, world.Env(), progress, CancellationToken.None);

        CleanupProgressSnapshot snapshot = progress.Snapshot();
        Assert.Equal(result.Categories.Count, snapshot.CategoriesFinished);
        Assert.Equal(result.Categories.Count, announced.Count);
        Assert.True(snapshot.ItemsSeen >= 1);
        Assert.True(snapshot.BytesFound >= 5000);
    }

    [Fact]
    public void Soft_refusals_are_overridable_only_after_nested_hard_checks_pass()
    {
        using var world = new CleanupWorld();
        world.Now = DateTime.UtcNow;
        string safe = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/result.trx");
        string blocked = world.Make("projects/other/TestResults");
        world.File("projects/other/TestResults/keep/secret.txt");
        CleanupSettings settings = world.Settings($$"""
            { "allowed": ["{{world.Projects}}"], "excluded": ["{{blocked}}/keep"],
              "categories": { "testOutput": { "folders": ["{{world.Projects}}"] } } }
            """);
        var environment = new CleanupEnvironment(new InUsePlatform(world.Platform), () => world.Now, null, world.Current, null)
            { GitCeiling = world.Root };

        CategoryResult category = CleanupScan.Run(settings, environment, new CleanupProgress(), CancellationToken.None)
            .Categories.Single(c => c.Id == "testOutput");
        RefusedItem soft = Assert.Single(category.Refused, item => item.Path == safe);
        Assert.Equal(RefusalKind.InUse, soft.Refusal.Kind);
        Assert.NotNull(soft.OverrideItem);
        Assert.NotNull(soft.Size);
        Assert.NotNull(soft.LastUsedUtc);
        RefusedItem hard = Assert.Single(category.Refused, item => item.Path == blocked);
        Assert.Equal(RefusalKind.Protected, hard.Refusal.Kind);
        Assert.Null(hard.OverrideItem);
        Assert.Null(hard.Size);
    }

    [Fact]
    public void Progress_announces_categories_before_work_and_reports_candidate_counts()
    {
        using var world = new CleanupWorld();
        for (int i = 0; i < 256; i++) world.File($"tmp/worker-agent-logs-1/{i:D3}.log");
        var progress = new CleanupProgress();
        IReadOnlyList<(string Id, string Title)>? ready = null;
        var updates = new ConcurrentBag<(string Id, long Count, bool Ready)>();
        progress.CategoriesReady += categories => ready = categories;
        progress.CategoryProgress += (id, count) => updates.Add((id, count, ready is not null));

        CleanupScanResult result = CleanupScan.Run(CleanupSettings.Default, world.Env(), progress, CancellationToken.None);

        Assert.NotNull(ready);
        Assert.Equal(result.Categories.Select(c => (c.Id, c.Title)), ready);
        Assert.All(updates, update => Assert.True(update.Ready));
        Assert.All(ready, category => Assert.Contains(updates, update => update.Id == category.Id && update.Count == 0));
        Assert.Contains(updates, update => update.Id == "workerLogs" && update.Count == 256);
    }

    private sealed class InUsePlatform(ICleanupPlatform inner) : ICleanupPlatform
    {
        public PlatformKind Kind => inner.Kind;
        public bool IsSupported => inner.IsSupported;
        public string HomeFolder => inner.HomeFolder;
        public string TempFolder => inner.TempFolder;
        public string UserToken => inner.UserToken;
        public bool RunsElevated => inner.RunsElevated;
        public bool BelongsToCurrentUser(string path) => inner.BelongsToCurrentUser(path);
        public InUseAnswer InUse(string path) => InUseAnswer.Yes;
        public int UncheckedProcesses => inner.UncheckedProcesses;
        public bool IsProcessRunning(int processId) => inner.IsProcessRunning(processId);
        public string? DeviceOf(string path) => inner.DeviceOf(path);
        public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) => inner.Measure(path, onEntry, cancellation);
    }

    [Fact]
    public void A_cancelled_scan_throws()
    {
        using var world = new CleanupWorld();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            CleanupScan.Run(CleanupSettings.Default, world.Env(), new CleanupProgress(), cancellation.Token));
    }

    [Fact]
    public void On_a_system_without_cleanup_the_scan_says_so_and_scans_nothing()
    {
        using var world = new CleanupWorld();
        world.File("tmp/worker-agent-logs-1/x.log");
        var platform = new UnsupportedCleanupPlatform(PlatformKind.Windows, world.Home, world.Temp);
        var environment = new CleanupEnvironment(platform, () => world.Now, null, world.Current, null);

        CleanupScanResult result = CleanupScan.Run(CleanupSettings.Default, environment, new CleanupProgress(), CancellationToken.None);

        Assert.Equal("Cleanup is not supported on this system yet (Windows).", result.Message);
        Assert.Empty(result.Categories);
    }

    [Fact]
    public void As_root_the_scan_refuses_and_scans_nothing()
    {
        using var world = new CleanupWorld();
        world.File("tmp/worker-agent-logs-1/x.log");
        var environment = new CleanupEnvironment(new ElevatedPlatform(world.Platform), () => world.Now, null, world.Current, null);

        CleanupScanResult result = CleanupScan.Run(CleanupSettings.Default, environment, new CleanupProgress(), CancellationToken.None);

        Assert.Contains("does not run as root", result.Message);
        Assert.Empty(result.Categories);
    }

    /// <summary>The Linux answers, but a process that runs with the rights of an administrator.</summary>
    private sealed class ElevatedPlatform(ICleanupPlatform inner) : ICleanupPlatform
    {
        public PlatformKind Kind => inner.Kind;

        public bool IsSupported => inner.IsSupported;

        public string HomeFolder => inner.HomeFolder;

        public string TempFolder => inner.TempFolder;

        public string UserToken => inner.UserToken;

        public bool RunsElevated => true;

        public bool BelongsToCurrentUser(string path) => inner.BelongsToCurrentUser(path);

        public InUseAnswer InUse(string path) => inner.InUse(path);

        public int UncheckedProcesses => inner.UncheckedProcesses;

        public bool IsProcessRunning(int processId) => inner.IsProcessRunning(processId);

        public string? DeviceOf(string path) => inner.DeviceOf(path);

        public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
            inner.Measure(path, onEntry, cancellation);
    }
}
