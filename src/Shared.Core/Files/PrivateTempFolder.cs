using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Shared.Core;

/// <summary>
/// A temporary folder for the user only, with a lock file that stays open while the folder is in use. A folder whose lock is free was left
/// by a process that stopped, so it is removed when the next one with the same prefix is made. Its name is the prefix, eight hex digits
/// and <c>.tmp</c>.
/// </summary>
public sealed class PrivateTempFolder : IDisposable
{
    private const string Suffix = ".tmp";
    private const string LockName = "lock";
    private const string KeepName = "keep";
    private const int HexLength = 8;
    private const int OwnerOnly = 0x1C0;
    private const int MakeAttempts = 10;

    // A folder without a lock file is only removed when it is this old, since another process may be making it right now.
    private static readonly TimeSpan StaleAge = TimeSpan.FromHours(1);

    // A lock file is made a moment before it is locked, so a free lock says nothing while the file is this new.
    private static readonly TimeSpan LockGrace = TimeSpan.FromMinutes(1);

    // The locks of kept folders that could not be marked, held for the life of the process so that no finalizer closes them.
    private static readonly System.Collections.Concurrent.ConcurrentBag<FileStream?> KeptLocks = [];

    private FileStream? _lock;
    private bool _disposed;

    private PrivateTempFolder(string folder)
    {
        Folder = folder;
    }

    /// <summary>The folder's full path.</summary>
    public string Folder { get; }

    /// <summary>
    /// Makes a new folder in <paramref name="parent"/>, which is made when it is missing, after removing the stale ones there. The folder is
    /// made for the user only from the start, so that it never exists with a wider mode, and an existing one is never used.
    /// </summary>
    /// <exception cref="IOException">The folder cannot be made, for example because the disk is full.</exception>
    public static PrivateTempFolder Create(string parent, string prefix)
    {
        Directory.CreateDirectory(parent);
        RemoveStale(parent, prefix);
        var temp = new PrivateTempFolder(MakeNew(parent, prefix, Suffix));
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            temp._lock = new FileStream(Path.Join(temp.Folder, LockName), options);
            return temp;
        }
        catch
        {
            temp.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Makes a new folder for the user only in <paramref name="parent"/>, named with the prefix, eight hex digits and the suffix, and returns
    /// its path. It has no lock, so only a name that <see cref="RemoveStale"/> matches is ever removed.
    /// </summary>
    /// <exception cref="IOException">The folder cannot be made.</exception>
    internal static string MakeNew(string parent, string prefix, string suffix)
    {
        for (int attempt = 0; ; attempt++)
        {
            string folder = Path.Join(parent, prefix + Guid.NewGuid().ToString("N")[..HexLength] + suffix);
            try
            {
                MakeOwnerOnly(folder);
                return folder;
            }
            catch (IOException) when (attempt < MakeAttempts - 1 && FileEntry.Kind(folder) != EntryKind.Missing)
            {
                // The name was taken in the meantime. Another name is tried.
            }
        }
    }

    /// <summary>
    /// Leaves the folder and what is in it for the user: it is neither removed now nor later as stale. When the mark for that cannot be
    /// written, the lock stays held, which protects the folder while this process runs.
    /// </summary>
    internal void Keep()
    {
        _disposed = true;
        try
        {
            File.WriteAllBytes(Path.Join(Folder, KeepName), []);
            _lock?.Dispose();
            _lock = null;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            KeptLocks.Add(_lock);
        }
    }

    /// <summary>Releases the lock and removes the folder with everything in it. A failure to remove it is ignored.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lock?.Dispose();
        _lock = null;
        Remove(Folder);
    }

    private static void MakeOwnerOnly(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            if (Path.Exists(folder))
            {
                throw new IOException($"The temporary folder cannot be made: '{folder}' exists.");
            }

            Directory.CreateDirectory(folder);
            return;
        }

        if (PrivateTempNative.MakeDirectory(folder, OwnerOnly) != 0)
        {
            int errno = Marshal.GetLastPInvokeError();
            throw new IOException($"The temporary folder cannot be made: {Marshal.GetPInvokeErrorMessage(errno)}", errno);
        }
    }

    /// <summary>
    /// Removes the folders with the prefix that earlier processes left when they stopped. Each one is checked on its own, and a failure only
    /// leaves that one. It does not throw for a parent that cannot be listed.
    /// </summary>
    public static void RemoveStale(string parent, string prefix)
    {
        string[] names;
        try
        {
            names = Directory.GetFileSystemEntries(parent);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return;
        }

        var folderName = new Regex("^" + Regex.Escape(prefix) + @"[0-9a-f]{8}\.tmp$", RegexOptions.CultureInvariant);
        DateTime cutoff = DateTime.UtcNow - StaleAge;
        foreach (string path in names)
        {
            try
            {
                if (folderName.IsMatch(Path.GetFileName(path)) && FileEntry.Kind(path) == EntryKind.Folder && IsStale(path, cutoff))
                {
                    Remove(path);
                }
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                // Left alone: it may be in use, or it cannot be read.
            }
        }
    }

    /// <summary>
    /// A folder is stale when its lock is free, and it is not marked to be kept. One without a lock file is stale only when it is old
    /// enough. A new lock is not even tried, since its maker may be about to take it, and would fail while it is held here.
    /// </summary>
    private static bool IsStale(string folder, DateTime cutoff)
    {
        if (FileEntry.Kind(Path.Join(folder, KeepName)) != EntryKind.Missing)
        {
            return false;
        }

        string lockPath = Path.Join(folder, LockName);
        switch (FileEntry.Kind(lockPath))
        {
            case EntryKind.Missing:
                return new DirectoryInfo(folder).LastWriteTimeUtc < cutoff;

            case EntryKind.File when File.GetLastWriteTimeUtc(lockPath) > DateTime.UtcNow - LockGrace:
                return false;

            case EntryKind.File:
                try
                {
                    // Some network file systems refuse an exclusive lock on a handle that only reads, and .NET ignores the refusal, so
                    // the lock would look free. The handle is therefore opened for writing too.
                    using (new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    {
                    }

                    return true;
                }
                catch (IOException)
                {
                    // Held by a process that is still running.
                    return false;
                }
                catch (UnauthorizedAccessException)
                {
                    return false;
                }

            default:
                // A link or anything else named like the lock is not touched.
                return false;
        }
    }

    /// <summary>Removes a folder as a delete does: links inside it are removed, not followed. A failure is ignored.</summary>
    private static void Remove(string path)
    {
        try
        {
            FileJob.Run(new FileJobRequest(FileJobKind.Delete, [path], Destination: null), new NoQuestionsHost(), new FileJobProgress(), CancellationToken.None);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            // Left in place. The next one that is made removes it once its lock is free.
        }
    }
}

/// <summary>The call a private folder needs from libc, which the library does not expose.</summary>
internal static partial class PrivateTempNative
{
    [LibraryImport("libc", EntryPoint = "mkdir", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int MakeDirectory(string path, int mode);
}
