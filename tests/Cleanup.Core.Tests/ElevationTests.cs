using Cleanup.Core.Config;
using Cleanup.Core.Deletion;
using Cleanup.Core.Safety;
using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>
/// A cleanup with the rights of an administrator: it runs only when the user agreed, takes the items of any user then, and stands for the user
/// who ran sudo. The process is not root here: the platform is told which user it acts as.
/// </summary>
public class ElevationTests
{
    private const uint SomeoneElse = 54321;

    private static uint Me => uint.Parse(TreeUsage.CurrentOwner, System.Globalization.CultureInfo.InvariantCulture);

    private static CleanupEnvironment Env(CleanupWorld world, string effectiveUser, uint? sudoUser = null, bool agreed = false) =>
        world.Env() with
        {
            Platform = new LinuxCleanupPlatform(world.Home, world.Temp, world.Proc, effectiveUser, sudoUser),
            AllowElevated = agreed,
        };

    private static CleanupScanResult Scan(CleanupWorld world, CleanupEnvironment environment) =>
        CleanupScan.Run(world.ProjectsSettings(), environment, new CleanupProgress(), CancellationToken.None);

    private static CategoryResult TestOutput(CleanupScanResult scan) => scan.Categories.Single(category => category.Id == "testOutput");

    private static string Results(CleanupWorld world)
    {
        string results = world.Make("projects/app/TestResults");
        world.File("projects/app/TestResults/r.trx", 500);
        return results;
    }

    [Fact]
    public void An_elevated_check_is_refused_without_the_agreement_and_runs_with_it()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld();
        string results = Results(world);

        CleanupScanResult refused = Scan(world, Env(world, "0", Me));
        CleanupScanResult agreed = Scan(world, Env(world, "0", Me, agreed: true));

        Assert.NotNull(refused.Message);
        Assert.Empty(refused.Categories);
        Assert.Equal(0, CleanupScan.CountEnabled(world.ProjectsSettings(), Env(world, "0", Me)));
        Assert.Null(agreed.Message);
        Assert.Equal(results, Assert.Single(TestOutput(agreed).Items).Path);
        Assert.Equal(agreed.Categories.Count, CleanupScan.CountEnabled(world.ProjectsSettings(), Env(world, "0", Me, agreed: true)));
    }

    [Fact]
    public void An_item_of_another_user_is_refused_without_the_rights_and_taken_and_marked_with_them()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld();
        string results = Results(world);

        // The process acts as another user than the one who made the files, and the agreement alone changes nothing.
        foreach (bool agreed in new[] { false, true })
        {
            RefusedItem refused = Assert.Single(TestOutput(Scan(world, Env(world, "54321", agreed: agreed))).Refused);
            Assert.Equal("belongs to another user", refused.Refusal.Text);
            Assert.Null(refused.OverrideItem);
        }

        ScanItem taken = Assert.Single(TestOutput(Scan(world, Env(world, "0", SomeoneElse, agreed: true))).Items);
        Assert.Equal(results, taken.Path);
        Assert.True(taken.OfOtherUser);

        Assert.False(Assert.Single(TestOutput(Scan(world, Env(world, "0", Me, agreed: true))).Items).OfOtherUser);
    }

    [Fact]
    public void Under_sudo_the_user_who_ran_it_is_the_one_stood_for()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld();

        Assert.Equal("54321", Env(world, "0", SomeoneElse).Platform.UserToken);
        Assert.Equal("0", Env(world, "0").Platform.UserToken);
        // Without root, what sudo recorded says who switched to this user, not whom this is for.
        Assert.Equal("1000", Env(world, "1000", SomeoneElse).Platform.UserToken);

        string session = world.Make("tmp/claude-54321/s/12345");
        CleanupScanResult scan = Scan(world, Env(world, "0", SomeoneElse, agreed: true));
        Assert.True(ScanAssert.Listed(scan.Categories.Single(category => category.Id == "claudeScratch"), session)
            || ScanAssert.Refused(scan.Categories.Single(category => category.Id == "claudeScratch"), session, RefusalKind.TooRecent));
    }

    [Fact]
    public void As_root_a_process_that_cannot_be_read_makes_usage_unknown_whoever_owns_it()
    {
        if (!OperatingSystem.IsLinux()) return;
        Skip.If(TreeUsage.CurrentOwner == "0", "Permissions are not enforced for root.");
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        string process = world.ProcessFolder(104);
        File.SetUnixFileMode(process, UnixFileMode.None);

        // As the current user sees the process of another one, and as root sees it: through the platform, which says that it is root.
        var ordinary = new ProcessPaths(world.Proc, ownerOf: _ => "54321");
        ICleanupPlatform root = Env(world, "0", SomeoneElse).Platform;

        Assert.Equal(InUseAnswer.No, ordinary.Check(box));
        Assert.Equal(1, ordinary.OtherUsersCount);
        Assert.Equal(InUseAnswer.Unknown, root.InUse(box));
        Assert.Equal(0, root.UncheckedProcesses);
    }

    [Fact]
    public void An_override_item_carries_its_owner_and_physical_path()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld { Now = DateTime.UtcNow };
        string results = Results(world);

        ScanItem item = Assert.Single(TestOutput(Scan(world, Env(world, "0", SomeoneElse, agreed: true))).Refused).OverrideItem!;

        Assert.True(item.OfOtherUser);
        Assert.Equal(PhysicalPath.Resolve(results), item.PhysicalPath);
    }

    [Fact]
    public void An_item_reached_through_a_link_in_an_allowed_folder_is_deleted()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld();
        string results = Results(world);
        string alias = Path.Combine(world.Root, "alias");
        Directory.CreateSymbolicLink(alias, world.Projects);
        CleanupSettings settings = world.Settings($$"""
            { "allowed": ["{{alias}}"], "categories": { "testOutput": { "folders": ["{{alias}}"] } } }
            """);
        CleanupScanResult scan = CleanupScan.Run(settings, world.Env(), new CleanupProgress(), CancellationToken.None);
        ScanItem item = Assert.Single(TestOutput(scan).Items);
        Assert.StartsWith(alias, item.Path);

        CleanupDeletionResult result = CleanupDeletion.Run([item], scan, new FileJobProgress(), CancellationToken.None);

        Assert.Equal([item], result.Deleted);
        Assert.False(Directory.Exists(results));
    }

    [Theory]
    [InlineData("projects")] // the allowed folder itself
    [InlineData("projects/app")]
    [InlineData("projects/app/TestResults")]
    public void A_folder_swapped_for_a_link_after_the_check_is_not_followed(string swapped)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld();
        Results(world);
        CleanupScanResult scan = Scan(world, world.Env());
        ScanItem item = Assert.Single(TestOutput(scan).Items);
        // Outside has the same names below the swapped folder.
        string kept = world.File("outside/" + Path.GetRelativePath(swapped, "projects/app/TestResults/r.trx"), 30);
        string folder = Path.Combine(world.Root, swapped);
        Directory.Move(folder, Path.Combine(world.Root, "aside"));
        Directory.CreateSymbolicLink(folder, Path.Combine(world.Root, "outside"));

        CleanupDeletionResult result = CleanupDeletion.Run([item], scan, new FileJobProgress(), CancellationToken.None);

        Assert.True(File.Exists(kept));
        // The item itself, when it became a link, is removed as a link.
        if (swapped != "projects/app/TestResults")
        {
            Assert.Empty(result.Deleted);
            Assert.Contains("is a link or not a folder", Assert.Single(result.Left).Reason);
        }
    }

    [Fact]
    public void An_item_that_only_seems_gone_behind_a_swapped_folder_is_left()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var world = new CleanupWorld();
        Results(world);
        CleanupScanResult scan = Scan(world, world.Env());
        ScanItem item = Assert.Single(TestOutput(scan).Items);
        string app = Path.Combine(world.Projects, "app");
        Directory.Move(app, Path.Combine(world.Root, "aside"));
        Directory.CreateSymbolicLink(app, world.Make("empty"));

        CleanupDeletionResult result = CleanupDeletion.Run([item], scan, new FileJobProgress(), CancellationToken.None);

        Assert.Empty(result.Deleted);
        Assert.Contains("is a link or not a folder", Assert.Single(result.Left).Reason);
    }

    [Fact]
    public void Git_runs_with_nothing_that_a_config_could_make_it_run_or_write()
    {
        System.Diagnostics.ProcessStartInfo start = GitState.StartInfo(Path.GetTempPath(), ["ls-files"]);

        Assert.Contains("core.fsmonitor=false", start.ArgumentList);
        Assert.Contains("core.hooksPath=/dev/null", start.ArgumentList);
        Assert.Equal(string.Empty, start.Environment["GIT_ALLOW_PROTOCOL"]);
        Assert.Equal("1", start.Environment["GIT_NO_LAZY_FETCH"]);
        Assert.Equal("0", start.Environment["GIT_TRACE2"]);
        Assert.Equal("0", start.Environment["GIT_TRACE2_EVENT"]);
        Assert.Equal("0", start.Environment["GIT_TRACE2_PERF"]);
        if (!OperatingSystem.IsWindows()) Assert.True(Path.IsPathFullyQualified(start.FileName));
    }
}
