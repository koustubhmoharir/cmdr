using System.Runtime.InteropServices;
using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Safety;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>The guard, one test per numbered rule of the design, on real folders in a temporary world.</summary>
public class GuardTests
{
    // DllImport rather than LibraryImport: the test project does not allow unsafe code.
    [DllImport("libc", EntryPoint = "link", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern int Link(string existing, string added);

    /// <summary>A candidate of the category (whose condition must fit the item) at the path, judged by the guard.</summary>
    private static CleanupRefusal? Judge(
        CleanupWorld world,
        string path,
        out TreeUsageReport? measure,
        string category = "dotnetBundles",
        CleanupSettings? settings = null,
        TimeSpan? idle = null,
        string? expectedIdentity = null,
        string? currentFolder = null)
    {
        var candidate = new CleanupCandidate(CleanupCategories.Find(category)!, path, idle ?? TimeSpan.FromDays(7), expectedIdentity);
        return CleanupGuard.Check(candidate, settings ?? CleanupSettings.Default, world.Env(currentFolder: currentFolder), new GitState(), out measure);
    }

    private static CleanupRefusal? Judge(CleanupWorld world, string path, string category = "dotnetBundles") =>
        Judge(world, path, out _, category);

    [Fact]
    public void Rule_1_an_item_outside_the_allowed_folders_is_protected()
    {
        using var world = new CleanupWorld();
        string outside = world.Make("outside/box");

        CleanupRefusal? refusal = Judge(world, outside);

        Assert.Equal(RefusalKind.Protected, refusal?.Kind);
    }

    [Fact]
    public void Rule_1_a_link_is_refused_and_its_target_is_not_entered()
    {
        using var world = new CleanupWorld();
        string target = world.Make("outside/target");
        world.File("outside/target/big.bin", 100_000);
        string link = Path.Combine(world.Make("tmp"), "linked");
        File.CreateSymbolicLink(link, target);

        CleanupRefusal? refusal = Judge(world, link, measure: out _);

        Assert.Equal(RefusalKind.Protected, refusal?.Kind);
        Assert.Equal("is a link", refusal?.Text);
    }

    [Fact]
    public void Rule_1_a_file_with_a_hard_link_outside_the_tree_gives_back_nothing()
    {
        using var world = new CleanupWorld();
        string file = world.File("tmp/box/shared.bin", 100_000);
        world.Make("outside");
        Assert.Equal(0, Link(file, Path.Combine(world.Root, "outside", "other.bin")));

        CleanupRefusal? refusal = Judge(world, file, measure: out TreeUsageReport? measure, category: "workerLogs");

        Assert.Null(refusal);
        Assert.Equal(0, measure!.AllocatedBytes);
    }

    [Fact]
    public void Rule_2_an_item_that_holds_the_current_folder_is_protected()
    {
        using var world = new CleanupWorld();
        world.Make("tmp/box");
        string current = world.Make("tmp/box/current");

        CleanupRefusal? refusal = Judge(world, Path.Combine(world.Root, "tmp", "box"), currentFolder: current, measure: out _);

        Assert.Equal(RefusalKind.Protected, refusal?.Kind);
        Assert.Equal("contains the current folder", refusal?.Text);
    }

    [Fact]
    public void Rule_3_an_excluded_name_deep_inside_the_item_protects_it()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        world.File("tmp/box/a/keep/file.txt");
        CleanupSettings settings = world.Settings("{ \"excluded\": [\"keep\"] }");

        CleanupRefusal? refusal = Judge(world, box, settings: settings, measure: out _);

        Assert.Equal(RefusalKind.Protected, refusal?.Kind);
    }

    [Fact]
    public void Rule_3_an_excluded_name_protects_everything_below_it()
    {
        using var world = new CleanupWorld();
        string inner = world.Make("tmp/KeepHelper/debug");
        string beside = world.Make("tmp/Other/debug");
        CleanupSettings settings = world.Settings("{ \"excluded\": [\"Keep*\"] }");

        Assert.Equal("is excluded", Judge(world, inner, settings: settings, measure: out _)?.Text);
        Assert.Null(Judge(world, beside, settings: settings, measure: out _));
    }

    [Fact]
    public void Rules_hold_for_the_physical_path_when_the_item_is_reached_through_a_link()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/real/box");
        Directory.CreateSymbolicLink(Path.Combine(world.Temp, "alias"), Path.Combine(world.Temp, "real"));
        string process = world.ProcessFolder(77);
        Directory.CreateSymbolicLink(Path.Combine(process, "cwd"), box);

        Assert.Equal(RefusalKind.InUse, Judge(world, Path.Combine(world.Temp, "alias", "box"))?.Kind);
    }

    [Fact]
    public void Rule_3_an_excluded_path_inside_the_item_protects_it_and_one_above_protects_what_is_below()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        string kept = world.Make("tmp/box/kept");
        CleanupSettings inside = world.Settings($"{{ \"excluded\": [\"{kept}\"] }}");
        CleanupSettings above = world.Settings($"{{ \"excluded\": [\"{box}\"] }}");

        Assert.Equal(RefusalKind.Protected, Judge(world, box, settings: inside, measure: out _)?.Kind);
        Assert.Equal(RefusalKind.Protected, Judge(world, kept, settings: above, measure: out _)?.Kind);
    }

    [Fact]
    public void Rule_4_a_folder_that_git_does_not_ignore_is_protected()
    {
        using var world = new CleanupWorld();
        string repo = world.Make("tmp/repo");
        CleanupWorld.Git(repo, "init", "-q");
        string other = world.Make("tmp/repo/other");

        CleanupRefusal? refusal = Judge(world, other, measure: out _);

        Assert.Equal(RefusalKind.Protected, refusal?.Kind);
        Assert.Equal("git does not ignore it", refusal?.Text);
    }

    [Fact]
    public void Rule_4_an_ignored_folder_with_a_tracked_file_in_it_is_protected()
    {
        using var world = new CleanupWorld();
        string repo = world.Make("tmp/repo");
        CleanupWorld.Git(repo, "init", "-q");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "out/\n");
        world.File("tmp/repo/out/tracked.txt");
        CleanupWorld.Git(repo, "add", "-f", "out/tracked.txt");

        CleanupRefusal? refusal = Judge(world, Path.Combine(repo, "out"), measure: out _);

        Assert.Equal(RefusalKind.Protected, refusal?.Kind);
        Assert.Equal("a file in it is tracked by git", refusal?.Text);
    }

    [Fact]
    public void Rule_4_an_ignored_folder_with_nothing_tracked_may_go()
    {
        using var world = new CleanupWorld();
        string repo = world.Make("tmp/repo");
        CleanupWorld.Git(repo, "init", "-q");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "ignoredclean/\n");
        string clean = world.Make("tmp/repo/ignoredclean");
        world.File("tmp/repo/ignoredclean/cache.bin");

        Assert.Null(Judge(world, clean, measure: out _));
    }

    [Fact]
    public void Rule_5_a_process_with_an_open_file_in_the_item_protects_it()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        string file = world.File("tmp/box/log.txt");
        string fds = Path.Combine(world.ProcessFolder(900), "fd");
        Directory.CreateDirectory(fds);
        File.CreateSymbolicLink(Path.Combine(fds, "3"), file);

        CleanupRefusal? refusal = Judge(world, box, measure: out _);

        Assert.Equal(RefusalKind.InUse, refusal?.Kind);
    }

    [Fact]
    public void Rule_5_a_process_table_that_cannot_be_read_refuses_the_item()
    {
        Skip.If(TreeUsage.CurrentOwner == "0", "Permissions are not enforced for root.");
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        string process = world.ProcessFolder(901);
        File.SetUnixFileMode(process, UnixFileMode.None);
        try
        {
            CleanupRefusal? refusal = Judge(world, box, measure: out _);

            Assert.Equal(RefusalKind.InUse, refusal?.Kind);
            Assert.Equal("the processes cannot be checked for it", refusal?.Text);
        }
        finally
        {
            File.SetUnixFileMode(process, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void Rule_6_an_item_changed_within_the_idle_time_is_too_recent()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        world.Now = DateTime.UtcNow;

        CleanupRefusal? refusal = Judge(world, box, idle: TimeSpan.FromDays(7), measure: out _);

        Assert.Equal(RefusalKind.TooRecent, refusal?.Kind);
    }

    [Fact]
    public void Rule_6_an_item_with_a_time_in_the_future_is_too_recent()
    {
        using var world = new CleanupWorld();
        string file = world.File("tmp/worker-agent-logs-1/future.log");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(2));
        world.Now = DateTime.UtcNow;

        CleanupRefusal? refusal = Judge(world, file, measure: out _, category: "workerLogs");

        Assert.Equal(RefusalKind.TooRecent, refusal?.Kind);
        Assert.Equal("has a time in the future", refusal?.Text);
    }

    [Fact]
    public void Rule_7_a_folder_inside_the_item_that_cannot_be_read_makes_it_unreadable()
    {
        Skip.If(TreeUsage.CurrentOwner == "0", "Permissions are not enforced for root.");
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        string locked = world.Make("tmp/box/locked");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            CleanupRefusal? refusal = Judge(world, box, measure: out _);

            Assert.Equal(RefusalKind.Unreadable, refusal?.Kind);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void Rule_8_an_entry_that_is_not_the_one_that_was_found_is_changed()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");

        CleanupRefusal? refusal = Judge(world, box, expectedIdentity: "1:2:3", measure: out _);

        Assert.Equal(RefusalKind.Changed, refusal?.Kind);
    }

    [Fact]
    public void Rule_8_an_item_that_no_longer_matches_its_category_is_changed()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");

        CleanupRefusal? refusal = Judge(world, box, category: "workerLogs", measure: out _);

        Assert.Equal(RefusalKind.Changed, refusal?.Kind);
        Assert.Equal("no longer matches its category", refusal?.Text);
    }

    [Fact]
    public void An_item_that_is_gone_is_changed()
    {
        using var world = new CleanupWorld();
        string gone = Path.Combine(world.Make("tmp"), "gone");

        CleanupRefusal? refusal = Judge(world, gone, measure: out _);

        Assert.Equal(RefusalKind.Changed, refusal?.Kind);
    }

    [Fact]
    public void A_folder_that_may_go_passes_every_rule()
    {
        using var world = new CleanupWorld();
        string box = world.Make("tmp/box");
        world.File("tmp/box/inner.bin", 5000);
        world.Now = DateTime.UtcNow.AddDays(30);

        Assert.Null(Judge(world, box, measure: out TreeUsageReport? measure));
        Assert.NotNull(measure);
        Assert.True(measure!.AllocatedBytes >= 5000);
    }
}
