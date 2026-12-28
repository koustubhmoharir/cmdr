using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;
using Shared.Core;

namespace Termex;

/// <summary>Owns one workspace lock for the lifetime of the UI. Other workspaces share the database,
/// taking a database write lock only for the duration of each transaction.</summary>
internal sealed class WorkspaceStore : IDisposable
{
    private const int SchemaVersion = 2;
    private static readonly object LockGate = new();
    private static readonly HashSet<string> HeldLocks = new(PathComparison.Comparer);
    private readonly SqliteConnection _connection;
    private readonly FileStream _lock;
    private readonly string _lockPath;
    private readonly string _key;
    private readonly object _gate = new();
    private bool _disposed;
    private Dictionary<string, (SavedTab Tab, int Position)>? _savedTabs;

    private WorkspaceStore(SqliteConnection connection, FileStream fileLock, string lockPath, string key)
        => (_connection, _lock, _lockPath, _key) = (connection, fileLock, lockPath, key);

    /// <summary>Opens the workspace of a folder, or the default one.</summary>
    /// <param name="directory">The workspace's folder, or null for the default workspace.</param>
    /// <param name="dataFolder">The folder of the database and the locks, or null for the user's own.</param>
    /// <param name="giveAway">
    /// Gives a new file to the user who ran sudo, or null for <see cref="UnixOwnership.GiveNewFileAway"/>. A test replaces it.
    /// </param>
    internal static WorkspaceStore Open(string? directory, string? dataFolder = null, Action<SafeFileHandle, string>? giveAway = null)
    {
        giveAway ??= UnixOwnership.GiveNewFileAway;
        FileStream? fileLock = null;
        SqliteConnection? connection = null;
        string? lockPath = null;
        bool registered = false;
        try
        {
            dataFolder ??= Path.GetDirectoryName(RecentFiles.DefaultStorePathFor("termex") ?? "")
                ?? throw new IOException("Cannot determine the workspace storage folder.");
            UnixOwnership.CreateDirectory(dataFolder);
            dataFolder = Path.TrimEndingDirectorySeparator(PhysicalPath.ResolveExisting(dataFolder));
            if (directory != null && !Directory.Exists(directory))
                throw new IOException($"Workspace directory does not exist: {directory}");
            // Prefixes ensure that the default workspace cannot collide with a real path.
            string key = directory == null ? "default:" : "directory:" + Path.TrimEndingDirectorySeparator(PhysicalPath.ResolveExisting(directory));
            if (OperatingSystem.IsWindows()) key = key.ToUpperInvariant();
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            string locks = Path.Combine(dataFolder, "workspace-locks");
            UnixOwnership.CreateDirectory(locks);
            lockPath = Path.Combine(locks, hash + ".lock");
            lock (LockGate)
            {
                if (!HeldLocks.Add(lockPath)) throw new IOException("This workspace is already open.");
                registered = true;
            }
            bool newLock = !File.Exists(lockPath);
            try { fileLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) { throw new IOException($"Workspace {directory ?? "(default)"} is already in use or its lock cannot be opened.", ex); }
            if (newLock) giveAway(fileLock.SafeFileHandle, locks);
            string database = Path.Combine(dataFolder, "workspaces.db");
            CreateDatabaseFile(database, dataFolder, giveAway);
            connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, DefaultTimeout = 5, Pooling = false }.ToString());
            connection.Open();
            using (var transaction = connection.BeginTransaction())
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = transaction;
                cmd.CommandText = "PRAGMA user_version";
                long version = (long)cmd.ExecuteScalar()!;
                if (version > SchemaVersion) throw new IOException($"Workspace database version {version} is newer than this application supports.");
                if (version == 0)
                {
                    cmd.CommandText = """
                    CREATE TABLE IF NOT EXISTS workspaces (key TEXT PRIMARY KEY, active TEXT, last_browser TEXT, wrap INTEGER NOT NULL, line_numbers INTEGER NOT NULL, reading_width INTEGER);
                    CREATE TABLE IF NOT EXISTS tabs (workspace TEXT NOT NULL, id TEXT NOT NULL, position INTEGER NOT NULL, path TEXT, editor TEXT, state TEXT, PRIMARY KEY(workspace, id));
                    PRAGMA user_version = 2;
                    """;
                    cmd.ExecuteNonQuery();
                }
                if (version == 1)
                {
                    cmd.CommandText = "ALTER TABLE workspaces DROP COLUMN last_document; ALTER TABLE tabs DROP COLUMN origin; PRAGMA user_version = 2;";
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
            }
            return new WorkspaceStore(connection, fileLock, lockPath, key);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException or ArgumentException or NotSupportedException)
        {
            connection?.Dispose();
            fileLock?.Dispose();
            if (registered) lock (LockGate) HeldLocks.Remove(lockPath!);
            throw new IOException($"Unable to open workspace storage: {ex.Message}", ex);
        }
    }

    // Makes the empty database before SQLite does, so that a new one belongs to the user who ran sudo. SQLite takes an empty file as a
    // new database, and as root gives its journal files the database's owner itself.
    private static void CreateDatabaseFile(string database, string folder, Action<SafeFileHandle, string> giveAway)
    {
        if (!OperatingSystem.IsLinux() || File.Exists(database)) return;
        try
        {
            using var file = new FileStream(database, new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                // The mode SQLite creates a database with.
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
            });
            giveAway(file.SafeFileHandle, folder);
        }
        catch (IOException) when (File.Exists(database))
        {
            // Another workspace made it in the meantime.
        }
    }

    internal WorkspaceSession? Load()
    {
        lock (_gate)
        try
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT active,last_browser,wrap,line_numbers,reading_width FROM workspaces WHERE key=$key";
            cmd.Parameters.AddWithValue("$key", _key);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            string? active = GetString(reader, 0), browser = GetString(reader, 1);
            bool wrap = reader.GetBoolean(2), lines = reader.GetBoolean(3);
            int? width = reader.IsDBNull(4) ? null : reader.GetInt32(4);
            if (width is not (null or 80 or 100 or 120)) width = 100;
            reader.Close();
            cmd.CommandText = "SELECT id,path,editor,state FROM tabs WHERE workspace=$key ORDER BY position";
            using var tabsReader = cmd.ExecuteReader();
            var tabs = new List<SavedTab>();
            while (tabsReader.Read()) tabs.Add(new SavedTab(tabsReader.GetString(0), GetString(tabsReader, 1), GetString(tabsReader, 2), GetString(tabsReader, 3)));
            _savedTabs = tabs.Select((tab, position) => (tab, position)).ToDictionary(x => x.tab.Id, x => (x.tab, x.position));
            return new WorkspaceSession(active, browser, wrap, lines, tabs, width);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidCastException or OverflowException or FormatException)
        { throw new IOException($"Unable to load workspace storage: {ex.Message}", ex); }
    }

    private static string? GetString(SqliteDataReader reader, int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
    private static object Db(string? value) => (object?)value ?? DBNull.Value;

    internal void Save(WorkspaceSession session)
    {
        lock (_gate)
        try
        {
            if (_savedTabs == null)
            {
                Load();
                _savedTabs ??= new();
            }
            using var tx = _connection.BeginTransaction();
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO workspaces (key,active,last_browser,wrap,line_numbers,reading_width) VALUES ($key,$active,$browser,$wrap,$lines,$width)
                ON CONFLICT(key) DO UPDATE SET active=excluded.active,last_browser=excluded.last_browser,wrap=excluded.wrap,line_numbers=excluded.line_numbers,reading_width=excluded.reading_width
                WHERE active IS NOT excluded.active OR last_browser IS NOT excluded.last_browser OR wrap IS NOT excluded.wrap OR line_numbers IS NOT excluded.line_numbers OR reading_width IS NOT excluded.reading_width;
                """;
            cmd.Parameters.AddWithValue("$key", _key);
            cmd.Parameters.AddWithValue("$active", Db(session.Active));
            cmd.Parameters.AddWithValue("$browser", Db(session.LastBrowser));
            cmd.Parameters.AddWithValue("$wrap", session.Wrap);
            cmd.Parameters.AddWithValue("$lines", session.LineNumbers);
            cmd.Parameters.AddWithValue("$width", (object?)session.ReadingWidth ?? DBNull.Value);
            cmd.ExecuteNonQuery();
            var existing = new HashSet<string>(_savedTabs.Keys);
            var next = new Dictionary<string, (SavedTab Tab, int Position)>();
            for (int i = 0; i < session.Tabs.Count; i++)
            {
                var tab = session.Tabs[i];
                if (!next.TryAdd(tab.Id, (tab, i))) throw new IOException("Workspace contains duplicate tab IDs.");
                existing.Remove(tab.Id);
                if (_savedTabs.TryGetValue(tab.Id, out var old) && old.Tab == tab && old.Position == i) continue;
                cmd.Parameters.Clear();
                cmd.CommandText = """
                    INSERT INTO tabs (workspace,id,position,path,editor,state) VALUES ($key,$id,$position,$path,$editor,$state)
                    ON CONFLICT(workspace,id) DO UPDATE SET position=excluded.position,path=excluded.path,editor=excluded.editor,state=excluded.state;
                    """;
                cmd.Parameters.AddWithValue("$key", _key);
                cmd.Parameters.AddWithValue("$id", tab.Id);
                cmd.Parameters.AddWithValue("$position", i);
                cmd.Parameters.AddWithValue("$path", Db(tab.Path));
                cmd.Parameters.AddWithValue("$editor", Db(tab.Editor));
                cmd.Parameters.AddWithValue("$state", Db(tab.State));
                cmd.ExecuteNonQuery();
            }
            foreach (string id in existing)
            {
                cmd.Parameters.Clear();
                cmd.CommandText = "DELETE FROM tabs WHERE workspace=$key AND id=$id";
                cmd.Parameters.AddWithValue("$key", _key);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            _savedTabs = next;
        }
        catch (Exception ex) when (ex is SqliteException or UnauthorizedAccessException)
        { throw new IOException($"Unable to save workspace storage: {ex.Message}", ex); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _connection.Dispose();
            _lock.Dispose();
            lock (LockGate) HeldLocks.Remove(_lockPath);
        }
    }
}
