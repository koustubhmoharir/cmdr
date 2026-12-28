using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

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
    /// cancellation, so the target never shows a partial file. A move of a file whose other name it has already copied makes the temp
    /// file a hard link to that copy instead (see <see cref="TryLinkMoved"/>).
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
            FileIdentity.LinkState? moved = Moving && kind == EntryKind.File ? FileIdentity.TryReadLinkState(source) : null;
            bool linked = moved is { } other && TryLinkMoved(other, temp);
            if (!linked)
            {
                WriteTemp(source, kind, temp, folder);
            }

            FileIdentity.LinkState? written = moved is null ? null : FileIdentity.TryReadLinkState(temp);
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
            if (linked)
            {
                // A rename onto another name of the same file does nothing and leaves the temp name.
                DeleteQuietly(temp);
            }

            if (Moving)
            {
                // Before the source is deleted: the new name must be on the disk, not only the content.
                FlushFolder(folder);
            }

            if (moved is { } from && written is { } state)
            {
                _movedLinks.Record(from, new MovedLinks.Placed(target, state));
            }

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

        // A copy takes the mode without setuid, setgid and sticky, as cp does without -p.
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
            long written = CopyBytes(src, dst, OperatingSystem.IsLinux() && IsSparse(src.SafeFileHandle));

            // A move deletes the source next, so its copy must be on the disk by then. A plain copy has the source to fall back on, and forcing each
            // file to the disk would make copying many small files very slow.
            dst.Flush(flushToDisk: Moving);
            if (dst.Length != written)
            {
                throw new IOException($"The copy of '{source}' is {dst.Length} bytes, but {written} bytes were written.");
            }

            if (OperatingSystem.IsLinux())
            {
                // After the content, so that no write follows and clears setuid or setgid.
                mode = Moving
                    ? KeepForMove(src.SafeFileHandle, dst.SafeFileHandle, folder: false) ?? mode
                    : UnixAttributes.GroupBitsWithoutAcl(src.SafeFileHandle, mode);
            }

            UnixAttributes.TrySetMode(dst.SafeFileHandle, mode);
        }

        FileInfo after = new(source);
        if (after.Length != length || after.LastWriteTimeUtc != modified)
        {
            throw new IOException($"'{source}' changed while it was being copied.");
        }

        File.SetLastWriteTimeUtc(temp, modified);
    }

    /// <summary>
    /// Gives the target of a move to another file system what a rename would have kept, as mv does: owner and group when the system
    /// allows, then the ACLs and other extended attributes, as far as they can be copied. With <paramref name="ownerLater"/> only the
    /// group is given, and the owner stays.
    /// </summary>
    /// <returns>The mode to set on the target, or null when the owners cannot be read.</returns>
    [SupportedOSPlatform("linux")]
    private static UnixFileMode? KeepForMove(UnixAttributes.Node source, UnixAttributes.Node target, bool folder, bool ownerLater = false)
    {
        if (ReadOwnership(source) is not { } from)
        {
            return null;
        }

        UnixOwnership.KeepOwner(target, ownerLater ? uint.MaxValue : from.Uid, from.Gid);
        UnixAttributes.CopyOthers(source, target);
        UnixAttributes.TryCopyAcl(source, target);
        if (folder)
        {
            UnixAttributes.TryCopyAcl(source, target, UnixAttributes.DefaultAcl);
        }

        if (ReadOwnership(target) is not { } to)
        {
            return null;
        }

        UnixFileMode mode = MovedMode(from.Mode, sameOwners: from.Uid == to.Uid && from.Gid == to.Gid, folder);

        // Without the ACL, the group bits of the source's mode (its mask) could give the group more than it had.
        return UnixAttributes.Read(target, UnixAttributes.AccessAcl, out _) is null ? UnixAttributes.GroupBitsWithoutAcl(source, mode) : mode;

        static UnixOwnership.FileOwnership? ReadOwnership(UnixAttributes.Node node) =>
            node.Handle is { } handle ? UnixOwnership.TryReadOwnership(handle) : UnixOwnership.TryReadOwnership(node.Path!, followLink: false);
    }

    /// <summary>
    /// The mode of a moved item. setuid, setgid and sticky are kept only when the owner and group of the result are those of the source,
    /// except that a folder always keeps sticky.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static UnixFileMode MovedMode(UnixFileMode source, bool sameOwners, bool folder) =>
        sameOwners ? source : source & (folder ? Permissions | UnixFileMode.StickyBit : Permissions);

    /// <summary>Whether the file has holes: fewer blocks allocated than its length needs.</summary>
    [SupportedOSPlatform("linux")]
    private static bool IsSparse(SafeFileHandle file)
    {
        const int atEmptyPath = 0x1000;
        const uint statxSizeAndBlocks = 0x200 | 0x400;
        bool added = false;
        try
        {
            file.DangerousAddRef(ref added);
            return LinuxNative.Statx(file.DangerousGetHandle().ToInt32(), "", atEmptyPath, statxSizeAndBlocks, out LinuxNative.StatxBuffer stat) == 0
                && stat.Blocks * 512 < stat.Size;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            if (added)
            {
                file.DangerousRelease();
            }
        }
    }

    /// <summary>A test hook: told of each folder as it is flushed.</summary>
    internal static readonly AsyncLocal<Action<string>?> FolderFlushed = new();

    /// <summary>Writes a folder's entries to the disk, best effort: some file systems cannot flush a folder. Linux only.</summary>
    internal static void FlushFolder(string folder)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const int readOnlyCloseOnExec = 0x80000; // O_RDONLY | O_CLOEXEC
        int descriptor = LinuxNative.Open(folder, readOnlyCloseOnExec);
        if (descriptor < 0)
        {
            return;
        }

        _ = LinuxNative.FSync(descriptor);
        _ = LinuxNative.Close(descriptor);
        FolderFlushed.Value?.Invoke(folder);
    }

    /// <summary>
    /// Copies a link as a link with the same target text, so a relative link still points at the same thing from its new place. Its own
    /// modified time is kept, and a move keeps its owner and group when the system allows; the target is never touched.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private void CopyLinkOnUnix(string source, string temp, string folder)
    {
        var info = new FileInfo(source);
        string text = info.LinkTarget ?? throw new IOException($"'{source}' is no longer a link.");
        DateTime modified = info.LastWriteTimeUtc;
        File.CreateSymbolicLink(temp, text);

        GiveLinkAway(temp, folder);
        if (Moving && OperatingSystem.IsLinux() && UnixOwnership.TryReadOwnership(source, followLink: false) is { } from)
        {
            UnixOwnership.KeepOwner(temp, from.Uid, from.Gid);
            UnixAttributes.CopyOthers(source, temp);
        }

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

    /// <summary>
    /// Copies the stream in chunks. Cancellation is checked before each chunk, and progress is reported after it. With
    /// <paramref name="sparse"/>, a chunk of zeros is skipped, which leaves a hole.
    /// </summary>
    /// <returns>The bytes copied.</returns>
    private long CopyBytes(Stream source, Stream destination, bool sparse)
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
                    if (sparse)
                    {
                        destination.SetLength(total); // a hole at the end was only skipped over
                    }

                    return total;
                }

                if (sparse && buffer.AsSpan(0, read).IndexOfAnyExcept((byte)0) < 0)
                {
                    destination.Seek(read, SeekOrigin.Current);
                }
                else
                {
                    destination.Write(buffer, 0, read);
                }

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
