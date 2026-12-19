using Cleanup.Core.Config;
using Cleanup.Core.Scan;
using Cleanup.Core.Safety;

namespace Cleanup.Core.Tests;

/// <summary>Each category: what it finds, and each near miss that it must leave alone. The scan runs the real guard, on a temporary world.</summary>
public class CategoryTests
{
    [Fact]
    public void Go_build_cache_finds_an_old_entry_and_leaves_the_near_misses()
    {
        using var world = new CleanupWorld();
        string entry = world.File("home/.cache/go-build/ab/0123abcd-a");
        string notHex = world.File("home/.cache/go-build/ab/zz-a");
        string wrongBucket = world.File("home/.cache/go-build/abc/0123-a");
        string wrongSuffix = world.File("home/.cache/go-build/ab/0123-x");

        CategoryResult result = world.Scan(CleanupSettings.Default, "goBuildCache");

        Assert.True(ScanAssert.Listed(result, entry));
        Assert.True(ScanAssert.Absent(result, notHex));
        Assert.True(ScanAssert.Absent(result, wrongBucket));
        Assert.True(ScanAssert.Absent(result, wrongSuffix));
    }

    [Fact]
    public void Go_build_cache_keeps_a_large_entry_only_for_four_hours_and_a_small_one_for_two_days()
    {
        using var world = new CleanupWorld();
        string large = world.File("home/.cache/go-build/cd/cafe01-a", bytes: 21 * 1024 * 1024);
        string small = world.File("home/.cache/go-build/cd/cafe02-a");
        world.Now = DateTime.UtcNow.AddHours(5);

        CategoryResult result = world.Scan(CleanupSettings.Default, "goBuildCache");

        Assert.True(ScanAssert.Listed(result, large));
        Assert.True(ScanAssert.Refused(result, small, RefusalKind.TooRecent));
    }

    [Fact]
    public void Go_build_cache_uses_GOCACHE_when_it_is_set()
    {
        using var world = new CleanupWorld();
        string cache = world.Make("gocache");
        string entry = world.File("gocache/ef/0a1b-d");

        CategoryResult result = world.Scan(CleanupSettings.Default, "goBuildCache", goCache: cache);

        Assert.True(ScanAssert.Listed(result, entry));
    }

    [Fact]
    public void Go_build_temp_finds_a_build_folder_and_not_the_near_misses()
    {
        using var world = new CleanupWorld();
        string build = world.Make("tmp/go-build123");
        string noDigits = world.Make("tmp/go-build");
        string extra = world.Make("tmp/go-buildx1");

        CategoryResult result = world.Scan(CleanupSettings.Default, "goBuildTemp");

        Assert.True(ScanAssert.Listed(result, build));
        Assert.True(ScanAssert.Absent(result, noDigits));
        Assert.True(ScanAssert.Absent(result, extra));
    }

    [Fact]
    public void MSBuild_temp_finds_its_temp_folders_and_the_folder_of_an_ended_node_only()
    {
        using var world = new CleanupWorld();
        string temp = world.Make("tmp/MSBuildTempAbc");
        string ended = world.Make("tmp/MSBuild4242");
        string live = world.Make("tmp/MSBuild5151");
        world.ProcessFolder(5151);

        CategoryResult result = world.Scan(CleanupSettings.Default, "msbuildTemp");

        Assert.True(ScanAssert.Listed(result, temp));
        Assert.True(ScanAssert.Listed(result, ended));
        Assert.True(ScanAssert.Absent(result, live));
    }

    [Fact]
    public void Dotnet_pipes_of_an_ended_process_go_at_once_and_a_live_one_stays()
    {
        using var world = new CleanupWorld();
        string ended = world.File("tmp/clr-debug-pipe-999-abc");
        string diagnostic = world.File("tmp/dotnet-diagnostic-777-x");
        world.ProcessFolder(777);
        world.Now = DateTime.UtcNow; // no idle time: a file made now still goes

        CategoryResult result = world.Scan(CleanupSettings.Default, "dotnetPipes");

        Assert.True(ScanAssert.Listed(result, ended));
        Assert.True(ScanAssert.Absent(result, diagnostic));
    }

    [Fact]
    public void Vitest_cache_finds_a_21_character_folder_whose_only_entry_is_ssr()
    {
        using var world = new CleanupWorld();
        string cache = world.Make("tmp/abcdefghijklmnopqrstu");
        world.File("tmp/abcdefghijklmnopqrstu/ssr/entry.bin");
        string twenty = world.Make("tmp/abcdefghijklmnopqrst");
        world.File("tmp/abcdefghijklmnopqrst/ssr/entry.bin");
        string extra = world.Make("tmp/ABCDEFGHIJKLMNOPQRSTU");
        world.File("tmp/ABCDEFGHIJKLMNOPQRSTU/ssr/entry.bin");
        world.File("tmp/ABCDEFGHIJKLMNOPQRSTU/other.bin");

        CategoryResult result = world.Scan(CleanupSettings.Default, "vitestCaches");

        Assert.True(ScanAssert.Listed(result, cache));
        Assert.True(ScanAssert.Absent(result, twenty));
        Assert.True(ScanAssert.Absent(result, extra));
    }

    [Fact]
    public void Test_repository_without_remote_is_found_and_a_remote_or_extra_content_is_not()
    {
        using var world = new CleanupWorld();
        string repo = world.Make("tmp/tmpabcdefgh");
        world.File("tmp/tmpabcdefgh/.git/config", 8);
        string sevenChars = world.Make("tmp/tmpabcdefg");
        world.File("tmp/tmpabcdefg/.git/config", 8);
        string remote = world.Make("tmp/tmpabcdefi");
        world.File("tmp/tmpabcdefi/.git/config", 40);
        File.WriteAllText(Path.Combine(remote, ".git", "config"), "[remote \"origin\"]\n");
        string extra = world.Make("tmp/tmpabcdefj");
        world.File("tmp/tmpabcdefj/.git/config", 8);
        world.File("tmp/tmpabcdefj/notes.txt");

        CategoryResult result = world.Scan(CleanupSettings.Default, "testRepositories");

        Assert.True(ScanAssert.Listed(result, repo));
        Assert.True(ScanAssert.Absent(result, sevenChars));
        Assert.True(ScanAssert.Absent(result, remote));
        Assert.True(ScanAssert.Absent(result, extra));
    }

    [Fact]
    public void Empty_temp_folder_of_six_characters_is_found_and_a_folder_with_anything_in_it_is_not()
    {
        using var world = new CleanupWorld();
        string empty = world.Make("tmp/AbC123");
        string fiveCharacters = world.Make("tmp/AbC12");
        string notEmpty = world.Make("tmp/Zz9Zz9");
        world.File("tmp/Zz9Zz9/x.bin");

        CategoryResult result = world.Scan(CleanupSettings.Default, "emptyTempFolders");

        Assert.True(ScanAssert.Listed(result, empty));
        Assert.True(ScanAssert.Absent(result, fiveCharacters));
        Assert.True(ScanAssert.Absent(result, notEmpty));
    }

    [Fact]
    public void Dotnet_bundles_are_folders_two_levels_under_the_home_net_folder()
    {
        using var world = new CleanupWorld();
        string version = world.Make("home/.net/app/1.0");
        world.File("home/.net/app/readme.txt");

        CategoryResult result = world.Scan(CleanupSettings.Default, "dotnetBundles");

        Assert.True(ScanAssert.Listed(result, version));
        Assert.Single(result.Items);
    }

    [Fact]
    public void Test_output_finds_the_folders_and_files_within_six_levels_and_not_deeper_or_in_dependencies()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");
        string debugBinary = world.File("projects/app/__debug_bin123");
        string treesheet = world.File("projects/app/.treesheet/run.log");
        string deepLog = world.File("projects/app/.treesheet/watch/deep.log");
        string otherLog = world.File("projects/app/watch/other.log");
        string sixLevels = world.Make("projects/d1/d2/d3/d4/d5/TestResults");
        string sevenLevels = world.Make("projects/d1/d2/d3/d4/d5/d6/TestResults");
        string dependencies = world.Make("projects/app/node_modules/TestResults");

        CategoryResult result = world.Scan(world.ProjectsSettings(), "testOutput");

        Assert.True(ScanAssert.Listed(result, results));
        Assert.True(ScanAssert.Listed(result, debugBinary));
        Assert.True(ScanAssert.Listed(result, treesheet));
        Assert.True(ScanAssert.Listed(result, deepLog));
        Assert.True(ScanAssert.Absent(result, otherLog));
        Assert.True(ScanAssert.Listed(result, sixLevels));
        Assert.True(ScanAssert.Absent(result, sevenLevels));
        Assert.True(ScanAssert.Absent(result, dependencies));
    }

    [Fact]
    public void Test_output_is_not_looked_for_without_a_configured_folder()
    {
        using var world = new CleanupWorld();
        string results = world.Make("projects/app/TestResults");

        CategoryResult result = world.Scan(CleanupSettings.Default, "testOutput");

        Assert.Empty(result.Items);
        Assert.Equal("The config names no folder for it on this system.", result.Message);
        Assert.True(ScanAssert.Absent(result, results));
    }

    [Fact]
    public void Build_output_is_found_two_levels_down_without_an_App_Data_file_and_only_when_it_has_aged()
    {
        using var world = new CleanupWorld();
        string debug = world.Make("projects/bin/app/debug");
        string withData = world.Make("projects/bin/app2/debug");
        world.File("projects/bin/app2/debug/App_Data/state.db");
        string release = world.Make("projects/bin/app3/release");
        string recent = world.Make("projects/bin/app4/debug");
        world.Now = DateTime.UtcNow.AddDays(1);
        CategoryResult result = world.Scan(world.ProjectsSettings(), "dotnetBuildOutput");
        Assert.True(ScanAssert.Refused(result, recent, RefusalKind.TooRecent)); // made now, before the clock moved on

        world.Now = DateTime.UtcNow.AddDays(30);
        result = world.Scan(world.ProjectsSettings(), "dotnetBuildOutput");

        Assert.True(ScanAssert.Listed(result, debug));
        Assert.True(ScanAssert.Listed(result, release));
        Assert.True(ScanAssert.Absent(result, withData));
    }

    [Fact]
    public void NuGet_http_cache_lists_each_file_below_it()
    {
        using var world = new CleanupWorld();
        string file = world.File("home/.local/share/NuGet/http-cache/aa/bb.dat");

        CategoryResult result = world.Scan(CleanupSettings.Default, "nugetHttpCache");

        Assert.True(ScanAssert.Listed(result, file));
    }

    [Fact]
    public void npm_cache_is_the_folder_named_cacache_under_npm()
    {
        using var world = new CleanupWorld();
        string cache = world.Make("home/.npm/_cacache");
        string other = world.Make("home/.npm/other");

        CategoryResult result = world.Scan(CleanupSettings.Default, "npmCache");

        Assert.True(ScanAssert.Listed(result, cache));
        Assert.True(ScanAssert.Absent(result, other));
    }

    [Fact]
    public void Claude_scratch_lists_the_numbered_session_folders_of_the_user()
    {
        using var world = new CleanupWorld();
        string session = world.Make("tmp/claude-" + world.Platform.UserToken + "/s/12345");
        string named = world.Make("tmp/claude-" + world.Platform.UserToken + "/s/abc");
        string project = world.Make("tmp/claude-" + world.Platform.UserToken + "/-srv-app");
        string projectSession = world.Make("tmp/claude-" + world.Platform.UserToken + "/-srv-app/1b2c");

        CategoryResult result = world.Scan(CleanupSettings.Default, "claudeScratch");

        Assert.True(ScanAssert.Listed(result, session));
        Assert.True(ScanAssert.Absent(result, named));
        Assert.True(ScanAssert.Listed(result, projectSession));
        Assert.True(ScanAssert.Absent(result, project));
    }

    [Fact]
    public void Worker_logs_are_the_files_below_the_worker_folders_at_any_depth()
    {
        using var world = new CleanupWorld();
        string top = world.File("tmp/worker-agent-logs-1/x.log");
        string below = world.File("tmp/worker-agent-logs-1/sub/y.log");
        string elsewhere = world.File("tmp/other/z.log");

        CategoryResult result = world.Scan(CleanupSettings.Default, "workerLogs");

        Assert.True(ScanAssert.Listed(result, top));
        Assert.True(ScanAssert.Listed(result, below));
        Assert.True(ScanAssert.Absent(result, elsewhere));
    }

    // These categories take every file or folder in their folders, so a wrong folder must give nothing.
    [Theory]
    [InlineData("nugetHttpCache")]
    [InlineData("workerLogs")]
    [InlineData("dotnetBundles")]
    [InlineData("dotnetBuildOutput")]
    [InlineData("claudeScratch")]
    public void A_category_without_telling_names_takes_only_the_folder_it_expects(string category)
    {
        using var world = new CleanupWorld();
        world.File("projects/a/debug/1/x.log");
        CleanupSettings settings = world.Settings($$"""
            { "allowed": ["{{world.Projects}}"], "categories": { "{{category}}": { "folders": ["{{world.Projects}}"] } } }
            """);

        CategoryResult result = world.Scan(settings, category);

        Assert.Empty(result.Items);
        Assert.Empty(result.Refused);
        Assert.Contains("It takes only a folder named", result.Message);
    }

    [Theory]
    [InlineData("/home/me/.cache/go-build", "/home/me/.cache/go-build")]
    [InlineData("/cache/go-build/", "/cache/go-build")]
    [InlineData("/home/me", null)]
    [InlineData("/", null)]
    [InlineData("go-build", null)]
    [InlineData("off", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void GOCACHE_is_taken_only_as_a_full_path_of_a_folder_named_go_build(string? value, string? expected) =>
        Assert.Equal(expected, CleanupEnvironment.GoCache(value));
}
