using Microsoft.Data.Sqlite;
using Termex;

namespace Termex.Tests;

public sealed class WorkspaceStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "termex-store-" + Guid.NewGuid());
    private string Data => Path.Combine(_root, "data");
    private string DirectoryPath => Path.Combine(_root, "workspace");

    public WorkspaceStoreTests() => Directory.CreateDirectory(DirectoryPath);

    private static WorkspaceSession Session(params SavedTab[] tabs) => new("a", "a", true, false, tabs, 80);
    private static SavedTab Tab(string id) => new(id, null, null, "{}");

    [Fact]
    public void LocksWorkspaceAndKeepsDefaultDistinct()
    {
        using var first = WorkspaceStore.Open(DirectoryPath, Data);
        Assert.Throws<IOException>(() => WorkspaceStore.Open(DirectoryPath, Data));
        using var defaults = WorkspaceStore.Open(null, Data);
        first.Save(Session(Tab("a")));
        Assert.Null(defaults.Load());
        if (!OperatingSystem.IsWindows())
        {
            string alias = Path.Combine(_root, "alias");
            Directory.CreateSymbolicLink(alias, DirectoryPath);
            Assert.Throws<IOException>(() => WorkspaceStore.Open(alias, Data));
        }
    }

    [Fact]
    public void ReopensAndUpdatesAtomically()
    {
        using (var store = WorkspaceStore.Open(DirectoryPath, Data))
        {
            store.Save(Session(Tab("a"), Tab("b")));
            Assert.Throws<IOException>(() => store.Save(Session(Tab("c"), Tab("c"))));
            Assert.Equal(new[] { "a", "b" }, store.Load()!.Tabs.Select(t => t.Id));
            store.Save(Session(Tab("b"), new SavedTab("c", "/file", "text", "{}")));
        }
        using var reopened = WorkspaceStore.Open(DirectoryPath, Data);
        var loaded = reopened.Load()!;
        Assert.Equal(new[] { "b", "c" }, loaded.Tabs.Select(t => t.Id));
        Assert.Equal(80, loaded.ReadingWidth);
        Assert.Equal("/file", loaded.Tabs[1].Path);
    }

    [Fact]
    public void WriterSavesLatestAndFlushesOnDispose()
    {
        using var store = WorkspaceStore.Open(DirectoryPath, Data);
        using (var writer = new WorkspaceWriter(store))
        {
            writer.Queue(Session(Tab("a")), TimeSpan.FromMilliseconds(20));
            Assert.True(SpinWait.SpinUntil(() => store.Load() != null, TimeSpan.FromSeconds(5)));
            writer.Queue(Session(Tab("b")), TimeSpan.FromHours(1));
        }
        Assert.Equal("b", Assert.Single(store.Load()!.Tabs).Id);
    }

    [Fact]
    public void WriterReportsFailureAndRetriesOnFlush()
    {
        var store = WorkspaceStore.Open(DirectoryPath, Data);
        var writer = new WorkspaceWriter(store);
        store.Dispose();
        writer.Queue(Session(Tab("a")), TimeSpan.Zero);
        Assert.True(SpinWait.SpinUntil(() => writer.Error != null, TimeSpan.FromSeconds(5)));
        writer.Dispose();
        Assert.NotNull(writer.Error);
    }

    [Fact]
    public void MigratesVersionOneAndPreservesWorkspaceData()
    {
        Directory.CreateDirectory(Data);
        string db = Path.Combine(Data, "workspaces.db");
        using (var connection = new SqliteConnection($"Data Source={db};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE workspaces (key TEXT PRIMARY KEY, active TEXT, last_browser TEXT, last_document TEXT, wrap INTEGER NOT NULL, line_numbers INTEGER NOT NULL, reading_width INTEGER);
                CREATE TABLE tabs (workspace TEXT NOT NULL, id TEXT NOT NULL, position INTEGER NOT NULL, path TEXT, editor TEXT, origin TEXT, state TEXT, PRIMARY KEY(workspace,id));
                INSERT INTO workspaces VALUES ('default:', 'd', 'b', 'd', 1, 0, 80);
                INSERT INTO tabs VALUES ('default:', 'b', 0, NULL, NULL, NULL, '{}');
                INSERT INTO tabs VALUES ('default:', 'd', 1, '/file', 'text', 'b', '{}');
                PRAGMA user_version=1;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var store = WorkspaceStore.Open(null, Data))
        {
            var loaded = store.Load()!;
            Assert.Equal("d", loaded.Active);
            Assert.Equal("b", loaded.LastBrowser);
            Assert.Equal("/file", loaded.Tabs[1].Path);
            store.Save(loaded);
        }
        using var check = new SqliteConnection($"Data Source={db};Pooling=False");
        check.Open();
        using var query = check.CreateCommand();
        query.CommandText = "PRAGMA user_version";
        Assert.Equal(2L, query.ExecuteScalar());
        query.CommandText = "SELECT count(*) FROM pragma_table_info('tabs') WHERE name='origin'";
        Assert.Equal(0L, query.ExecuteScalar());
        query.CommandText = "SELECT count(*) FROM pragma_table_info('workspaces') WHERE name='last_document'";
        Assert.Equal(0L, query.ExecuteScalar());
    }

    [Fact]
    public void RejectsFutureSchema()
    {
        Directory.CreateDirectory(Data);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(Data, "workspaces.db")};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA user_version=100";
            cmd.ExecuteNonQuery();
        }
        Assert.Throws<IOException>(() => WorkspaceStore.Open(null, Data));
    }

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void NewFilesAreGivenToTheUserBeforeSqliteOpensTheDatabase()
    {
        // Giving a file away does nothing without root, so what is given is recorded.
        if (!OperatingSystem.IsLinux()) return;
        var given = new List<(string Name, long Length, string Folder)>();
        void Give(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string folder)
        {
            string name = new FileInfo($"/proc/self/fd/{handle.DangerousGetHandle()}").LinkTarget!;
            given.Add((Path.GetFileName(name), new FileInfo(name).Length, folder));
        }

        using (var store = WorkspaceStore.Open(DirectoryPath, Data, Give))
        {
            store.Save(Session(Tab("a")));
        }

        Assert.Equal(2, given.Count);
        Assert.EndsWith(".lock", given[0].Name);
        Assert.Equal(Path.Combine(Data, "workspace-locks"), given[0].Folder);
        Assert.Equal(("workspaces.db", 0L, Data), given[1]);
        given.Clear();
        using var again = WorkspaceStore.Open(DirectoryPath, Data, Give);
        Assert.Empty(given);
        Assert.Equal("a", Assert.Single(again.Load()!.Tabs).Id);
    }
}
