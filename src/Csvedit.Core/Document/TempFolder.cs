using System.Security.Cryptography;

namespace Csvedit.Core.Document;

/// <summary>
/// A folder for one document's temp files: <c>root/&lt;12 random hex&gt;/</c>, with a lock file in it that stays open (<see cref="FileShare.None"/>)
/// until the folder is disposed. A later start of the program finds the folders whose owner is gone with <see cref="CleanupStale"/>: their
/// lock file can be opened. Disposing closes the lock and deletes the folder with its files.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    private const string LockName = "lock";

    /// <summary>How long a folder without a lock file is kept: a folder being created has none for a moment.</summary>
    private static readonly TimeSpan NoLockGrace = TimeSpan.FromMinutes(10);

    private FileStream? _lock;
    private bool _disposed;

    private TempFolder(string path, FileStream @lock)
    {
        Path = path;
        _lock = @lock;
    }

    /// <summary>The folder's full path.</summary>
    public string Path { get; }

    /// <summary>Creates a new folder under root (and root itself when it is missing), with its lock file open.</summary>
    /// <exception cref="IOException">The folder or its lock file cannot be created.</exception>
    public static TempFolder Create(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        string path = System.IO.Path.Combine(root, Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant());
        Directory.CreateDirectory(path);
        try
        {
            var @lock = new FileStream(System.IO.Path.Combine(path, LockName), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            return new TempFolder(path, @lock);
        }
        catch
        {
            DeleteQuietly(path);
            throw;
        }
    }

    /// <summary>A new file path inside the folder, named with prefix and a random part. The file is not created.</summary>
    /// <exception cref="ObjectDisposedException">The folder has been disposed.</exception>
    public string NewFilePath(string prefix, string extension = ".csv")
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return System.IO.Path.Combine(Path, prefix + Guid.NewGuid().ToString("N") + extension);
    }

    /// <summary>Closes the lock and deletes the folder with its files. A folder that cannot be deleted now is left behind.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lock?.Dispose();
        _lock = null;
        DeleteQuietly(Path);
    }

    /// <summary>
    /// Deletes the folders under root whose owner is gone: a folder whose lock file can be opened with <see cref="FileShare.None"/> (no other
    /// process holds it), or a folder without a lock file that was last written more than 10 minutes ago. A folder whose lock is held is
    /// skipped. Never throws.
    /// </summary>
    public static void CleanupStale(string root)
    {
        if (string.IsNullOrEmpty(root)) return;
        string[] folders;
        try
        {
            if (!Directory.Exists(root)) return;
            folders = Directory.GetDirectories(root);
        }
        catch (IOException)
        {
            // Nothing to clean: the root cannot be listed.
            return;
        }
        catch (UnauthorizedAccessException)
        {
            // Nothing to clean, as for IOException.
            return;
        }

        foreach (string folder in folders)
        {
            if (IsStale(folder)) DeleteQuietly(folder);
        }
    }

    /// <summary>
    /// True when the lock file can be opened exclusively; or, with no lock file, when the folder was last written more than
    /// <see cref="NoLockGrace"/> ago (a folder still being created has no lock file yet).
    /// </summary>
    private static bool IsStale(string folder)
    {
        string lockPath = System.IO.Path.Combine(folder, LockName);
        try
        {
            if (!File.Exists(lockPath)) return DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) > NoLockGrace;
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            // Held by a live owner (or unreadable): skipped.
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            // Held or denied: skipped, as for IOException.
            return false;
        }
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
            // Left behind: it is in the temp area of this program.
        }
        catch (UnauthorizedAccessException)
        {
            // Left behind, as for IOException.
        }
    }
}
