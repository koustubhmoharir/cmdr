using Cleanup.Core.Categories;
using Cleanup.Core.Config;
using Cleanup.Core.Safety;
using Cleanup.Core.Scan;
using Shared.Core;

namespace Cleanup.Core.Tests;

/// <summary>SQL Server's transaction logs: shown with their sizes, never deleted, and not mistaken for absent where they cannot be seen.</summary>
public class SqlServerLogsTests
{
    private const string Id = "sqlServerLogs";

    [Fact]
    public void Log_files_directly_in_a_configured_folder_are_shown_with_their_sizes_and_cannot_be_selected()
    {
        using var world = new CleanupWorld();
        string log = world.File("sql/a.ldf", bytes: 8192);
        string upper = world.File("sql/B.LDF");
        world.File("sql/a.mdf");
        world.File("sql/a.ldf.bak");
        world.File("sql/below/c.ldf");
        world.Make("sql/folder.ldf");
        File.CreateSymbolicLink(Path.Join(world.Root, "sql", "link.ldf"), log);

        // The folder is not an allowed one, which does not matter, as nothing is deleted.
        CategoryResult result = world.Scan(Folders(world, "sql"), Id);

        Assert.Null(result.Message);
        Assert.Empty(result.Items);
        Assert.Equal(new[] { upper, log }.Order(StringComparer.Ordinal), result.Refused.Select(item => item.Path));
        Assert.All(result.Refused, item =>
        {
            Assert.Equal(RefusalKind.Protected, item.Refusal.Kind);
            Assert.Equal(result.Why, item.Refusal.Text);
            Assert.Null(item.OverrideItem);
            Assert.True(item.Size > 0);
            Assert.NotNull(item.LastUsedUtc);
        });
        Assert.Equal(result.Why, result.ProtectionReason);
        Assert.True(result.Rebuildable);
    }

    [Fact]
    public void Another_category_deletes_neither_a_log_file_nor_a_folder_that_holds_one_also_with_the_category_disabled()
    {
        using var world = new CleanupWorld();
        string build = world.Make("tmp/go-build1");
        world.File("tmp/go-build1/db/x.Ldf");
        string direct = world.File("tmp/worker-agent-logs-1/y.LDF");

        foreach (bool enabled in new[] { true, false })
        {
            CleanupSettings settings = world.Settings($$"""{ "categories": { "sqlServerLogs": { "enabled": {{(enabled ? "true" : "false")}} } } }""");

            RefusedItem folder = Assert.Single(world.Scan(settings, "goBuildTemp").Refused);
            RefusedItem file = Assert.Single(world.Scan(settings, "workerLogs").Refused);

            Assert.Equal(build, folder.Path);
            Assert.Equal(RefusalKind.Protected, folder.Refusal.Kind);
            Assert.Null(folder.OverrideItem);
            Assert.Equal(direct, file.Path);
            Assert.Equal("is excluded", file.Refusal.Text);
            Assert.Null(file.OverrideItem);
        }
    }

    [SkippableTheory]
    [InlineData("closed", "closed/data")] // The wanted folder is not even seen to exist.
    [InlineData("closed/data", "closed/data")]
    [InlineData("closed", "closed/*/data")]
    public void A_folder_that_cannot_be_listed_is_named_instead_of_looking_empty(string closed, string wanted)
    {
        Skip.If(Environment.IsPrivilegedProcess, "Root can list every folder.");
        using var world = new CleanupWorld();
        world.File("closed/data/a.ldf");
        File.SetUnixFileMode(Path.Join(world.Root, closed), UnixFileMode.None);

        CategoryResult result = world.Scan(Folders(world, wanted), Id);

        Assert.Equal($"Run smgr as root to see the log sizes: {Path.Join(world.Root, closed)} cannot be read.", result.Message);
        Assert.Empty(result.Refused);
    }

    [SkippableFact]
    public void The_logs_of_the_other_folders_are_listed_beside_the_message()
    {
        Skip.If(Environment.IsPrivilegedProcess, "Root can list every folder.");
        using var world = new CleanupWorld();
        string log = world.File("open/a.ldf");
        string closed = world.Make("closed");
        File.SetUnixFileMode(closed, UnixFileMode.None);

        CategoryResult result = world.Scan(Folders(world, "open", "closed"), Id);

        Assert.EndsWith($"{closed} cannot be read.", result.Message, StringComparison.Ordinal);
        Assert.Equal(log, Assert.Single(result.Refused).Path);
    }

    [SkippableFact]
    public void An_elevated_run_is_not_told_to_run_as_root()
    {
        Skip.If(Environment.IsPrivilegedProcess, "Root can list every folder.");
        using var world = new CleanupWorld();
        string closed = world.Make("closed");
        File.SetUnixFileMode(closed, UnixFileMode.None);
        var environment = world.Env() with { Platform = new FakePlatform(world.Platform) { RunsElevated = true }, AllowElevated = true };

        CleanupScanResult scan = CleanupScan.Run(Folders(world, "closed"), environment, new CleanupProgress(), CancellationToken.None);

        Assert.Equal($"{closed} cannot be read.", scan.Categories.Single(c => c.Id == Id).Message);
    }

    [Fact]
    public void A_folder_that_is_only_missing_gives_the_usual_message()
    {
        using var world = new CleanupWorld();

        CategoryResult result = world.Scan(Folders(world, "nowhere/data"), Id);

        Assert.StartsWith("None of its folders exists: ", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void On_Windows_the_folders_of_the_installed_instances_and_of_LocalDB_are_looked_in()
    {
        using var world = new CleanupWorld();
        string registered = world.Make("registered");
        string log = world.File("registered/a.ldf");
        string localDb = world.File("home/b.ldf");
        string instance = world.File("home/AppData/Local/Microsoft/Microsoft SQL Server Local DB/Instances/MSSQLLocalDB/c.ldf");
        var platform = new FakePlatform(world.Platform) { Kind = PlatformKind.Windows, SqlServerFolders = [registered] };
        var environment = world.Env() with { Platform = platform };

        CleanupScanResult scan = CleanupScan.Run(CleanupSettings.Default, environment, new CleanupProgress(), CancellationToken.None);

        CategoryResult result = scan.Categories.Single(c => c.Id == Id);
        Assert.Equal(new[] { log, localDb, instance }.Order(StringComparer.Ordinal), result.Refused.Select(item => item.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void On_Linux_the_default_is_the_data_folder_of_SQL_Server()
    {
        using var world = new CleanupWorld();

        Assert.Equal(["/var/opt/mssql/data"], CleanupCategories.Find(Id)!.DefaultFolders(world.Env()));
    }

    // Settings with the category's folders below the world's root, ticked, which must not matter.
    private static CleanupSettings Folders(CleanupWorld world, params string[] folders) =>
        world.Settings($$"""
        { "categories": { "sqlServerLogs": { "selected": true, "folders": [{{string.Join(", ", folders.Select(f => $"\"{world.Root}/{f}\""))}}] } } }
        """);

    /// <summary>The Linux answers, with a chosen system, rights and registered SQL Server folders.</summary>
    private sealed class FakePlatform(ICleanupPlatform inner) : ICleanupPlatform
    {
        public PlatformKind Kind { get; init; } = inner.Kind;

        public bool RunsElevated { get; init; }

        public IReadOnlyList<string> SqlServerFolders { get; init; } = [];

        public bool IsSupported => inner.IsSupported;

        public string HomeFolder => inner.HomeFolder;

        public string TempFolder => inner.TempFolder;

        public string UserToken => inner.UserToken;

        public bool BelongsToCurrentUser(string path) => inner.BelongsToCurrentUser(path);

        public InUseAnswer InUse(string path) => inner.InUse(path);

        public int UncheckedProcesses => inner.UncheckedProcesses;

        public bool IsProcessRunning(int processId) => inner.IsProcessRunning(processId);

        public string? DeviceOf(string path) => inner.DeviceOf(path);

        public TreeUsageReport Measure(string path, Func<string, bool>? onEntry, CancellationToken cancellation) =>
            inner.Measure(path, onEntry, cancellation);
    }
}
