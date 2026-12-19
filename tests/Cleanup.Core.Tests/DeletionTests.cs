using System.Diagnostics;
using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Deletion;
using Cleanup.Core.Scan;
using Cleanup.Core.Safety;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>The deletion: what it removes, what it leaves and why, and that it never goes outside the check it was given.</summary>
public class DeletionTests
{
    private static CleanupScanResult Scan(CleanupWorld world) =>
        CleanupScan.Run(world.ProjectsSettings(), world.Env(), new CleanupProgress(), CancellationToken.None);

    private static ScanItem Item(CleanupScanResult scan, string path) =>
        scan.Categories.SelectMany(category => category.Items).Single(item => item.Path == path);

    [Fact]
    public void Refused_item_requires_approval_and_exact_scan_item()
    {
        using var world = new CleanupWorld();
        string path = world.Make("projects/app/TestResults");
        var item = new ScanItem(path, "testOutput", 100, 1, null);
        var refused = new RefusedItem(path, 100, new CleanupRefusal(RefusalKind.TooRecent, "recent"), item);
        var scan = new CleanupScanResult(null, [new CategoryResult("testOutput", "Test output", null, [], [refused], "", "", true, true, [])]);
        var approved = new HashSet<string> { path };
        Assert.Single(CleanupDeletion.Run([item], scan, [], new FileJobProgress(), CancellationToken.None).Left);
        Assert.Single(CleanupDeletion.Run([item with { Size = 99 }], scan, [], new FileJobProgress(), CancellationToken.None, approved).Left);
        Assert.Single(CleanupDeletion.Run([item], scan, [], new FileJobProgress(), CancellationToken.None, approved).Deleted);
    }

    [Fact]
    public void A_listed_item_is_deleted_and_reported_with_its_bytes()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/r.trx", 5000);
        CleanupScanResult scan = Scan(world);
        ScanItem item = Item(scan, results);

        CleanupDeletionResult result = CleanupDeletion.Run([item], scan, [], new FileJobProgress(), CancellationToken.None);

        Assert.False(Directory.Exists(results));
        Assert.Equal([item], result.Deleted);
        Assert.Equal(item.Size, result.DeletedBytes);
        Assert.Empty(result.Left);
        Assert.False(result.Cancelled);
    }

    [Fact]
    public void A_link_inside_an_item_is_removed_as_a_link_and_what_it_points_to_is_kept()
    {
        using var world = new CleanupWorld();
        string outside = world.File("projects/keep/important.txt", 300);
        string results = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/r.trx", 5000);
        File.CreateSymbolicLink(Path.Combine(results, "link"), outside);
        CleanupScanResult scan = Scan(world);

        CleanupDeletionResult result = CleanupDeletion.Run([Item(scan, results)], scan, [], new FileJobProgress(), CancellationToken.None);

        Assert.Single(result.Deleted);
        Assert.False(Directory.Exists(results));
        Assert.True(File.Exists(outside));
        Assert.Equal(300, new FileInfo(outside).Length);
    }

    [Fact]
    public void A_read_only_folder_inside_an_item_keeps_the_item_with_the_reason()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        string locked = world.Make("projects/app/TestResults/locked");
        world.File("projects/app/TestResults/locked/x.trx", 100);
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        CleanupScanResult scan = Scan(world);

        CleanupDeletionResult result = CleanupDeletion.Run([Item(scan, results)], scan, [], new FileJobProgress(), CancellationToken.None);

        Assert.Empty(result.Deleted);
        Assert.Contains("x.trx", Assert.Single(result.Left).Reason); // the entry that failed, not only the item
        Assert.True(Directory.Exists(results));
        Assert.True(File.Exists(Path.Combine(locked, "x.trx")));
    }

    [Fact]
    public void An_item_that_is_gone_before_the_deletion_counts_as_deleted()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/r.trx", 5000);
        CleanupScanResult scan = Scan(world);
        ScanItem item = Item(scan, results);
        Directory.Delete(results, recursive: true);

        CleanupDeletionResult result = CleanupDeletion.Run([item], scan, [], new FileJobProgress(), CancellationToken.None);

        Assert.Equal([item], result.Deleted);
        Assert.Empty(result.Left);
    }

    [Fact]
    public void An_item_that_holds_an_open_document_is_kept_with_the_reason()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        string document = world.File("projects/app/TestResults/r.trx", 5000);
        CleanupScanResult scan = Scan(world);

        CleanupDeletionResult result = CleanupDeletion.Run([Item(scan, results)], scan, [document], new FileJobProgress(), CancellationToken.None);

        Assert.Empty(result.Deleted);
        LeftItem left = Assert.Single(result.Left);
        Assert.Contains("open document", left.Reason);
        Assert.True(File.Exists(document));
    }

    [Fact]
    public void A_path_that_the_check_did_not_list_is_refused_and_not_touched()
    {
        using var world = new CleanupWorld();
        string outside = world.File("projects/keep/important.txt", 300);
        CleanupScanResult scan = Scan(world);
        var notListed = new ScanItem(Path.GetDirectoryName(outside)!, "testOutput", 300, 1, null);

        CleanupDeletionResult result = CleanupDeletion.Run([notListed], scan, [], new FileJobProgress(), CancellationToken.None);

        Assert.Empty(result.Deleted);
        Assert.Single(result.Left);
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void A_cancelled_run_deletes_nothing_and_reports_what_is_left()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/r.trx", 5000);
        CleanupScanResult scan = Scan(world);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        CleanupDeletionResult result = CleanupDeletion.Run([Item(scan, results)], scan, [], new FileJobProgress(), cancelled.Token);

        Assert.True(result.Cancelled);
        Assert.Empty(result.Deleted);
        Assert.Single(result.Left);
        Assert.True(Directory.Exists(results));
    }

    [Fact]
    public async Task The_deletion_started_on_its_own_thread_returns_the_same_result()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/r.trx", 5000);
        CleanupScanResult scan = Scan(world);

        CleanupDeletionResult result = await CleanupDeletion.StartAsync(
            [Item(scan, results)], scan, [], new FileJobProgress(), CancellationToken.None);

        Assert.Single(result.Deleted);
        Assert.False(Directory.Exists(results));
    }

    [Fact]
    public void Many_small_items_take_linear_time()
    {
        static TimeSpan Time(CleanupWorld world, int count, string folder)
        {
            var items = new List<ScanItem>(count);
            for (int i = 0; i < count; i++)
            {
                string dir = world.Make($"{folder}/item{i:D5}");
                File.WriteAllBytes(Path.Combine(dir, "a.bin"), new byte[10]);
                items.Add(new ScanItem(dir, "testOutput", 4096, 2, null));
            }

            var scan = new CleanupScanResult(
                null,
                [new CategoryResult("testOutput", "Test output", null, items, [], "", "", true, true, [])]);
            var stopwatch = Stopwatch.StartNew();
            CleanupDeletionResult result = CleanupDeletion.Run(items, scan, [], new FileJobProgress(), CancellationToken.None);
            stopwatch.Stop();
            Assert.Equal(count, result.Deleted.Count);
            return stopwatch.Elapsed;
        }

        using var world = new CleanupWorld();
        TimeSpan small = Time(world, 2000, "projects/small");
        TimeSpan large = Time(world, 8000, "projects/large");

        // Linear work is about four times the small run; quadratic work would be about sixteen times it.
        Assert.True(
            large <= TimeSpan.FromSeconds(Math.Max(small.TotalSeconds * 8, 2)),
            $"2,000 items took {small}, 8,000 items took {large}");
    }
}
