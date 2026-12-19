using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>What a check reports besides its items: the time it ended, the configured paths that are not there, the disk space, and the configuration check.</summary>
public class ScanReportTests
{
    [Fact]
    public void The_check_reports_the_time_it_ended()
    {
        using var world = new CleanupWorld();

        CleanupScanResult scan = CleanupScan.Run(world.ProjectsSettings(), world.Env(), new CleanupProgress(), CancellationToken.None);

        Assert.Equal(world.Now, scan.CheckedAtUtc);
    }

    [Fact]
    public void Configured_paths_that_do_not_exist_are_reported_with_their_member()
    {
        using var world = new CleanupWorld();
        string missingAllowed = Path.Combine(world.Root, "no-such-allowed");
        string missingExcluded = Path.Combine(world.Root, "no-such-excluded");
        string missingFolder = Path.Combine(world.Root, "no-such-folder");
        string presentFolder = world.Make("projects/present");
        CleanupSettings settings = world.Settings($$"""
        {
          "allowed": ["{{missingAllowed}}", "{{world.Projects}}"],
          "excluded": ["{{missingExcluded}}", "~/no-such-home-path", "NoSuchName"],
          "categories": {
            "testOutput": { "folders": ["{{missingFolder}}", "{{presentFolder}}", "{{world.Projects}}/*"] }
          }
        }
        """);

        CleanupScanResult scan = CleanupScan.Run(settings, world.Env(), new CleanupProgress(), CancellationToken.None);

        var missing = scan.Missing.Select(item => (item.Path, item.Member)).ToList();
        Assert.Contains((missingAllowed, "allowed"), missing);
        Assert.Contains((missingExcluded, "excluded"), missing);
        Assert.Contains((missingFolder, "categories.testOutput.folders"), missing);
        Assert.Contains((Path.Combine(world.Home, "no-such-home-path"), "excluded"), missing);
        Assert.DoesNotContain(missing, item => item.Path == presentFolder);
        Assert.DoesNotContain(missing, item => item.Path == world.Projects);
        Assert.DoesNotContain(missing, item => item.Member == "excluded" && item.Path.EndsWith("NoSuchName", StringComparison.Ordinal));
    }

    [Fact]
    public void A_path_of_the_other_system_is_not_reported_as_missing()
    {
        using var world = new CleanupWorld();
        CleanupSettings settings = world.Settings("""{ "allowed": ["C:\\no-such-windows-folder"], "excluded": ["C:/no-such"] }""");

        CleanupScanResult scan = CleanupScan.Run(settings, world.Env(), new CleanupProgress(), CancellationToken.None);

        Assert.Empty(scan.Missing);
    }

    [Fact]
    public void The_category_result_carries_what_the_tab_shows()
    {
        using var world = new CleanupWorld();

        CategoryResult result = world.Scan(world.ProjectsSettings(), "testOutput");

        Assert.Equal(CleanupCategories.Find("testOutput")!.Title, result.Title);
        Assert.False(string.IsNullOrEmpty(result.Why));
        Assert.False(string.IsNullOrEmpty(result.Cost));
        Assert.True(result.Rebuildable);
        Assert.True(result.StartsTicked);
        Assert.Contains(world.Projects, result.Folders);
    }

    [Fact]
    public void Disk_space_names_the_mount_that_holds_the_path_and_never_throws()
    {
        using var world = new CleanupWorld();

        DiskSpaceInfo? space = DiskSpace.Of(world.Root);
        DiskSpaceInfo? nothing = DiskSpace.Of("\0not a path");

        Assert.NotNull(space);
        Assert.True(space!.FreeBytes >= 0);
        Assert.True(world.Root.StartsWith(space.Mount, StringComparison.Ordinal));
        Assert.Null(nothing);
    }
}
