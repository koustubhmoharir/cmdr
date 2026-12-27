using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>The copy of one file or link. The copy is written to a temp file beside the target, then renamed into place.</summary>
internal sealed partial class FileJobRun
{
    /// <summary>Cancellation is checked before each chunk, so a copy stops well within the 1 MiB the job promises.</summary>
    private const int ChunkSize = 64 * 1024;

    private const int AtFdcwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const int ErrorRequestAborted = 1235;
    private const uint CopyFileFailIfExists = 0x1;
    private const uint CopyFileCopySymlink = 0x800;
    private const uint ProgressCancel = 1;
    private const string SudoUidVariable = "SUDO_UID";
    private const string SudoGidVariable = "SUDO_GID";

    /// <summary>
    /// Writes a copy of <paramref name="source"/> to a new temp file in the target's folder, then renames it to <paramref name="target"/>.
    /// Returns true when the name was taken meanwhile, with nothing written to the target. The temp file is deleted on any failure or
    /// cancellation, so the target never shows a partial file.
    /// </summary>
    private bool CopyToTarget(string source, EntryKind kind, string target, bool replace)
    {
        string folder = Path.GetDirectoryName(target)!;
        string temp = Path.Join(folder, ".termex-" + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        bool placed = false;
        EntryKind originalKind = replace && _batchHost is not null ? FileEntry.Kind(target) : EntryKind.Missing;
        string? originalIdentity = originalKind != EntryKind.Missing ? BatchIdentity(target) : null;
        (long? Size, DateTime? Modified) originalDetails = DetailsOf(target, originalKind);
        try
        {
            WriteTemp(source, kind, temp, folder);
            if (replace && _batchHost is not null &&
                (FileEntry.Kind(target) != originalKind || BatchIdentity(target) != originalIdentity || DetailsOf(target, originalKind) != originalDetails || _host.Guard("overwrite", target) is not null))
                return true;
            RenameOutcome outcome = TryRename(temp, target, replace);
            if (outcome == RenameOutcome.Taken)
            {
                return true;
            }

            if (outcome != RenameOutcome.Renamed)
            {
                throw new IOException($"The copy of '{source}' could not be put in place.");
            }

            placed = true;
            return false;
        }
        finally
        {
            if (!placed)
            {
                DeleteQuietly(temp);
            }
        }
    }

    private void WriteTemp(string source, EntryKind kind, string temp, string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            CopyWithWindowsApi(source, kind, temp);
        }
        else if (kind == EntryKind.Link)
        {
            CopyLinkOnUnix(source, temp, folder);
        }
        else
        {
            CopyFileOnUnix(source, temp, folder);
        }
    }

    /// <summary>
    /// Copies a regular file through its open handle, then checks that it did not change while it was read. The length and modified time
    /// are taken when it is opened; a change by the time it has been read is an error, so a copy is never silently wrong.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private void CopyFileOnUnix(string source, string temp, string folder)
    {
        using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
        FileInfo first = new(source);
        long length = first.Length;
        DateTime modified = first.LastWriteTimeUtc;

        // The mode is copied without setuid, setgid and sticky, as cp does without -p.
        UnixFileMode mode = File.GetUnixFileMode(src.SafeFileHandle) & Permissions;
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        };

        using (var dst = new FileStream(temp, options))
        {
            UnixOwnership.GiveNewFileAway(dst.SafeFileHandle, folder);
            long written = CopyBytes(src, dst);

            // A move deletes the source next, so its copy must be on the disk by then. A plain copy has the source to fall back on, and forcing each
            // file to the disk would make copying many small files very slow.
            dst.Flush(flushToDisk: Moving);
            if (dst.Length != written)
            {
                throw new IOException($"The copy of '{source}' is {dst.Length} bytes, but {written} bytes were written.");
            }

            File.SetUnixFileMode(dst.SafeFileHandle, mode);
        }

        FileInfo after = new(source);
        if (after.Length != length || after.LastWriteTimeUtc != modified)
        {
            throw new IOException($"'{source}' changed while it was being copied.");
        }

        File.SetLastWriteTimeUtc(temp, modified);
    }

    /// <summary>
    /// Copies a link as a link with the same target text, so a relative link still points at the same thing from its new place. Its owner and
    /// its own modified time are kept; the target is never touched.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private void CopyLinkOnUnix(string source, string temp, string folder)
    {
        var info = new FileInfo(source);
        string text = info.LinkTarget ?? throw new IOException($"'{source}' is no longer a link.");
        DateTime modified = info.LastWriteTimeUtc;
        File.CreateSymbolicLink(temp, text);

        GiveLinkAway(temp, folder);
        if (LinuxNative.UtimensAt(AtFdcwd, temp, ToTimes(modified), AtSymlinkNofollow) != 0)
        {
            throw NativeFailure(Marshal.GetLastPInvokeError());
        }
    }

    /// <summary>Gives a link this process has just created in <paramref name="folder"/> to the owner that a new file there would get.</summary>
    [UnsupportedOSPlatform("windows")]
    internal static void GiveLinkAway(string link, string folder)
    {
        if (UnixOwnership.IsRoot)
        {
            // The same owner rule as a new file, applied to the link itself. Failure is ignored, as UnixOwnership does.
            try
            {
                if (UnixOwnership.OwnerForNewItem(folder, Environment.GetEnvironmentVariable(SudoUidVariable), Environment.GetEnvironmentVariable(SudoGidVariable)) is { } owner)
                {
                    LinuxNative.LChown(link, owner.Uid, owner.Gid);
                }
            }
            catch (IOException)
            {
                // The link keeps the owner it was created with.
            }
        }
    }

    /// <summary>
    /// Copies a file or link with CopyFileEx, which keeps the attributes and alternate streams, and reports progress to the job. The length
    /// and modified time are checked as on Unix.
    /// NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private void CopyWithWindowsApi(string source, EntryKind kind, string temp)
    {
        if (kind == EntryKind.Link && Directory.Exists(source))
        {
            // CopyFileEx copies links to files only.
            string text = new DirectoryInfo(source).LinkTarget ?? throw new IOException($"'{source}' is not a link that can be copied.");
            Directory.CreateSymbolicLink(temp, text);
            return;
        }

        FileInfo first = new(source);
        long length = kind == EntryKind.File ? first.Length : 0;
        DateTime modified = first.LastWriteTimeUtc;
        long reported = 0;
        WindowsNative.CopyProgressRoutine routine = (total, transferred, streamSize, streamTransferred, streamNumber, reason, sourceFile, destinationFile, data) =>
        {
            if (_cancel.IsCancellationRequested)
            {
                return ProgressCancel;
            }

            _progress.AddBytes(transferred - reported);
            reported = transferred;
            return 0;
        };

        uint flags = CopyFileFailIfExists | (kind == EntryKind.Link ? CopyFileCopySymlink : 0);
        int ok = WindowsNative.CopyFileEx(ExtendedPath(source), ExtendedPath(temp), routine, 0, 0, flags);
        int error = ok == 0 ? Marshal.GetLastPInvokeError() : 0;
        GC.KeepAlive(routine);
        if (ok == 0)
        {
            if (error == ErrorRequestAborted)
            {
                throw new OperationCanceledException(_cancel);
            }

            throw NativeFailure(error);
        }

        if (kind != EntryKind.File)
        {
            return;
        }

        FileInfo after = new(source);
        if (after.Length != length || after.LastWriteTimeUtc != modified)
        {
            throw new IOException($"'{source}' changed while it was being copied.");
        }

        if (new FileInfo(temp).Length != length)
        {
            throw new IOException($"The copy of '{source}' is not the same length as the original.");
        }
    }

    /// <summary>Copies the stream in chunks. Cancellation is checked before each chunk, and progress is reported after it.</summary>
    /// <returns>The bytes copied.</returns>
    private long CopyBytes(Stream source, Stream destination)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            long total = 0;
            while (true)
            {
                _cancel.ThrowIfCancellationRequested();
                int read = source.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    return total;
                }

                destination.Write(buffer, 0, read);
                total += read;
                _progress.AddBytes(read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>A timespec pair with the time as both access and modified time, so a link's own time is kept.</summary>
    [UnsupportedOSPlatform("windows")]
    internal static LinuxNative.TimesPair ToTimes(DateTime utc)
    {
        long ticks = (utc - DateTime.UnixEpoch).Ticks;
        long seconds = ticks / TimeSpan.TicksPerSecond;
        long nanoseconds = ticks % TimeSpan.TicksPerSecond * 100;
        if (nanoseconds < 0)
        {
            seconds--;
            nanoseconds += 1_000_000_000;
        }

        return new LinuxNative.TimesPair
        {
            AccessSeconds = seconds,
            AccessNanoseconds = nanoseconds,
            ModifySeconds = seconds,
            ModifyNanoseconds = nanoseconds,
        };
    }

    /// <summary>
    /// The path in the form that the native calls take at any length. .NET does this for its own calls.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static string ExtendedPath(string path)
    {
        const int longest = 240; // below the 248 that a folder's path is limited to without the prefix
        if (path.Length < longest || path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return path;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            EntryKind kind = FileEntry.Kind(path);
            if (kind == EntryKind.Missing)
            {
                return;
            }

            if (kind == EntryKind.File && OperatingSystem.IsWindows())
            {
                File.SetAttributes(path, FileAttributes.Normal); // the copy of a read-only file is read-only, and could not be deleted
            }

            DeleteLeaf(path, kind);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            // The temp file is left behind. The error that stopped the copy is the one reported.
        }
    }

    private static IOException NativeFailure(int code) => new(Marshal.GetPInvokeErrorMessage(code), code);
}
