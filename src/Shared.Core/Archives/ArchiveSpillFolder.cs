using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Shared.Core;

/// <summary>
/// The temporary folder that holds a plain tar made from a compressed one. The folder is for the user only, and holds a lock file that stays
/// open while the folder is in use. A folder whose lock is free was left by a process that stopped, so it is removed when the next one is made.
/// </summary>
internal sealed class ArchiveSpillFolder : IDisposable
{
    private const string Prefix = "termex-archive-";
    private const string Suffix = ".tmp";
    private const string LockName = "lock";
    private const int HexLength = 8;
    private const int OwnerOnly = 0x1C0;
    private const int WriteAccess = 2;
    private const int MakeAttempts = 10;

    // A folder without a lock file is only removed when it is this old, since another process may be making it right now.
    private static readonly TimeSpan StaleAge = TimeSpan.FromHours(1);

    // A lock file is made a moment before it is locked, so a free lock says nothing while the file is this new.
    private static readonly TimeSpan LockGrace = TimeSpan.FromMinutes(1);
    private static readonly Regex FolderName = new(@"^termex-archive-[0-9a-f]{8}\.tmp$", RegexOptions.CultureInvariant);

    private FileStream? _lock;
    private bool _disposed;

    private ArchiveSpillFolder(string folder)
    {
        Folder = folder;
    }

    /// <summary>The folder's full path.</summary>
    internal string Folder { get; }

    /// <summary>
    /// Makes a new folder in <paramref name="parent"/>, after removing the stale ones there. The folder is made for the user only from the
    /// start, so that it never exists with a wider mode.
    /// </summary>
    /// <exception cref="IOException">The folder cannot be made, for example because the disk is full.</exception>
    internal static ArchiveSpillFolder Create(string parent)
    {
        Directory.CreateDirectory(parent);
        RemoveStale(parent);
        for (int attempt = 0; ; attempt++)
        {
            string folder = System.IO.Path.Join(parent, Prefix + Guid.NewGuid().ToString("N")[..HexLength] + Suffix);
            try
            {
                MakeOwnerOnly(folder);
            }
            catch (IOException) when (attempt < MakeAttempts - 1 && FileEntry.Kind(folder) != EntryKind.Missing)
            {
                // The name was taken in the meantime. Another name is tried.
                continue;
            }

            var spill = new ArchiveSpillFolder(folder);
            try
            {
                spill._lock = new FileStream(System.IO.Path.Join(folder, LockName), new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                });
                return spill;
            }
            catch
            {
                spill.Dispose();
                throw;
            }
        }
    }

    /// <summary>The folder that <see cref="Create"/> uses when none is given: TMPDIR when it is set, else /var/tmp on Linux when it is writable, else the system's.</summary>
    internal static string DefaultParent
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("TMPDIR");
            if (!string.IsNullOrEmpty(configured))
            {
                return configured;
            }

            // /tmp is often held in memory, so the disk's own temporary folder is preferred where there is one.
            if (OperatingSystem.IsLinux() && Directory.Exists("/var/tmp") && ArchiveSpillNative.Access("/var/tmp", WriteAccess) == 0)
            {
                return "/var/tmp";
            }

            return System.IO.Path.GetTempPath();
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
            Directory.CreateDirectory(folder);
            return;
        }

        if (ArchiveSpillNative.MakeDirectory(folder, OwnerOnly) != 0)
        {
            int errno = Marshal.GetLastPInvokeError();
            throw new IOException($"The temporary folder cannot be made: {Marshal.GetPInvokeErrorMessage(errno)}", errno);
        }
    }

    /// <summary>Removes the folders of earlier processes that stopped. Each one is checked on its own, and a failure only leaves that one.</summary>
    private static void RemoveStale(string parent)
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

        DateTime cutoff = DateTime.UtcNow - StaleAge;
        foreach (string path in names)
        {
            try
            {
                if (FolderName.IsMatch(System.IO.Path.GetFileName(path)) && FileEntry.Kind(path) == EntryKind.Folder && IsStale(path, cutoff))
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
    /// A folder is stale when its lock is free. One without a lock file is stale only when it is old enough. A new lock is not even tried, since
    /// its maker may be about to take it, and would fail while it is held here.
    /// </summary>
    private static bool IsStale(string folder, DateTime cutoff)
    {
        string lockPath = System.IO.Path.Join(folder, LockName);
        switch (FileEntry.Kind(lockPath))
        {
            case EntryKind.Missing:
                return new DirectoryInfo(folder).LastWriteTimeUtc < cutoff;

            case EntryKind.File when File.GetLastWriteTimeUtc(lockPath) > DateTime.UtcNow - LockGrace:
                return false;

            case EntryKind.File:
                try
                {
                    using (new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.None))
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

/// <summary>The two calls the spill folder needs from libc, which the library does not expose.</summary>
internal static partial class ArchiveSpillNative
{
    [LibraryImport("libc", EntryPoint = "mkdir", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int MakeDirectory(string path, int mode);

    [LibraryImport("libc", EntryPoint = "access", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Access(string path, int mode);
}
