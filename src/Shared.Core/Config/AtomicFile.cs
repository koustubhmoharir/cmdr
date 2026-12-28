using System.Runtime.ExceptionServices;
using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// Replaces a file's content, atomically when it can. The content plus a trailing '\n' is written to a hidden temp file beside the
/// destination, flushed to disk, and then moved over the destination. <see cref="WriteExact"/> does the same with the bytes written
/// unchanged, without the '\n'. The streaming overload <see cref="WriteExact(string, Action{Stream})"/> does the same with the content
/// written by a delegate, which must not read the destination (in the in-place fallback it writes the destination). The rules below
/// apply to all of them.
/// <list type="bullet">
/// <item>A symbolic link is followed. The final target (see <see cref="PhysicalPath"/>) is replaced and the link itself is left
/// intact. A dangling link is an <see cref="IOException"/>, thrown before anything is created. So is a link whose target goes
/// through a missing or non-directory component (such as <c>missing/../file</c>), which the file system would refuse to open.</item>
/// <item>For a path that is not a link, the parent directory is created if needed.</item>
/// <item>On Unix, an existing destination keeps its owner, group and permission bits exactly, including setuid, setgid and sticky,
/// except that setuid is dropped when the saved file will belong to another user than the destination did. The temp file is created
/// with mode 0600, then given the destination's owner and group, then its ACL, then its mode, before any content is written, so the
/// umask cannot narrow the mode and Linux's clearing of setuid and setgid on a chown is undone. A write by a non-root user clears setuid and
/// setgid too, so the mode is set once more after the content is written. An in-place write restores the mode the same way when
/// this process owns the file.</item>
/// <item>On Unix, a process that is not root and does not own an existing destination must be able to write it, or the save throws
/// <see cref="UnauthorizedAccessException"/>. The destination is then replaced, and the saved file is owned by the saving user,
/// unless the CMDR_KEEP_OWNER environment variable is set to a non-empty value, in which case it is written in place. A root
/// process always replaces the destination and keeps its owner and group.</item>
/// <item>On Linux, the saved file has exactly the destination's POSIX access ACL, and none that it would inherit from the folder. A
/// new file keeps what it inherits. When the ACL cannot be read or set, for a reason other than the file system having no ACLs, the
/// destination is written in place instead. Other extended attributes (user, security and trusted) are copied as far as the system
/// allows, except file capabilities, which a write drops too.</item>
/// <item>On Linux, a destination that has hard links is written in place, so that all its names show the new content. The content is
/// first written completely to the temp file and flushed to disk, and then copied into the destination, so the writer runs once and a
/// failure of it leaves the destination unchanged. When the copy fails, the temp file is kept, and the <see cref="IOException"/> says
/// that the destination may be damaged and names the temp file. When the temp file cannot be created because the folder is not
/// writable, the destination is written in place directly. A destination that cannot be opened for writing but may be replaced (a
/// read-only file of this user in a writable folder) is replaced like any other, which ends the link: the other names keep the old
/// content.</item>
/// <item>On Windows and other systems, a destination that has hard links is replaced like any other: the saved name becomes a file of
/// its own, and the other names keep the old content.</item>
/// <item>The temp file is a hidden file with a short name of its own, so that a destination with the longest name can be saved.</item>
/// <item>On Unix, when the temp file cannot be given the destination's owner or group (for example the user is not a member of the
/// group), the destination is written in place instead.</item>
/// <item>On Unix where statx is unavailable, an existing destination is replaced only when this process owns it, and is otherwise
/// written in place. No owner is changed.</item>
/// <item>On Linux, when the application runs as root, a new file or folder it creates is owned by the user who ran sudo, or by the parent folder's
/// owner without sudo (see <see cref="UnixOwnership"/>). An existing file keeps its owner.</item>
/// <item>On Windows, an existing destination is replaced with File.Replace so that its ACL is kept. A new file is moved into place.
/// If File.Replace fails with error 1176 the destination has already been removed, so the temp file is moved into place instead,
/// or kept and named in the error when that fails too. The Windows path is unverified: it has not been run on Windows.</item>
/// <item>An existing destination is overwritten in place instead (not atomic, but the file, its owner and its permissions stay as
/// they are) when creating the temp file or replacing the destination is denied (a directory that is not writable, a sticky
/// directory, a file system that refuses the chmod, or a Windows ACL that allows writing the file but not deleting it).</item>
/// <item>The temp file is deleted on failure, if it can be, except where it is kept as said above. A failed delete does not hide the
/// error that caused it.</item>
/// </list>
/// </summary>
public static class AtomicFile
{
    private const string KeepOwnerVariable = "CMDR_KEEP_OWNER";
    private const int Enotsup = 95;
    private const int MaxTempNames = 100;

    /// <summary>A test hook: when set, it gives the temp file's names.</summary>
    internal static readonly AsyncLocal<Func<string>?> TempName = new();

    /// <summary>Replaces the file at <paramref name="path"/> with <paramref name="content"/> followed by a single '\n'.</summary>
    /// <exception cref="IOException">The path is a dangling symbolic link or a link loop, or the file cannot be written or replaced.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public static void Write(string path, ReadOnlySpan<byte> content)
    {
        Write(path, content, keepOtherOwners: KeepOtherOwnersFromEnvironment());
    }

    /// <summary>
    /// Replaces the file at <paramref name="path"/> with exactly <paramref name="content"/>: no '\n' is added, so the file holds the
    /// bytes given and nothing else. Every rule of <see cref="Write(string, ReadOnlySpan{byte})"/> applies.
    /// </summary>
    /// <exception cref="IOException">The path is a dangling symbolic link or a link loop, or the file cannot be written or replaced.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public static void WriteExact(string path, ReadOnlySpan<byte> content)
    {
        WriteExact(path, content, keepOtherOwners: KeepOtherOwnersFromEnvironment());
    }

    /// <summary>
    /// Replaces the file at <paramref name="path"/> with exactly the bytes that <paramref name="write"/> writes to the stream it is given.
    /// Every rule of <see cref="Write(string, ReadOnlySpan{byte})"/> applies.
    /// The stream is the temp file (or, in the in-place fallback, the destination itself), so <paramref name="write"/> must not read the destination:
    /// it would see a partly written file in the fallback. When <paramref name="write"/> throws, the temp file is deleted and the destination is
    /// unchanged, except in the in-place fallback, which is not atomic (as documented for in-place writes). A destination with hard
    /// links is unchanged too, unless its folder is not writable.
    /// </summary>
    /// <exception cref="IOException">The path is a dangling symbolic link or a link loop, or the file cannot be written or replaced.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public static void WriteExact(string path, Action<Stream> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        WriteExact(path, write, keepOtherOwners: KeepOtherOwnersFromEnvironment());
    }

    /// <summary>
    /// <see cref="Write(string, ReadOnlySpan{byte})"/> with the opt-out given explicitly. When <paramref name="keepOtherOwners"/> is
    /// true, an existing file this process does not own (and which is not root) is written in place, so its owner stays the same.
    /// </summary>
    internal static void Write(string path, ReadOnlySpan<byte> content, bool keepOtherOwners) =>
        WriteCore(path, ContentWriter(content, trailingNewline: true), keepOtherOwners);

    /// <summary>
    /// <see cref="WriteExact(string, ReadOnlySpan{byte})"/> with the opt-out given explicitly. See <see cref="Write(string, ReadOnlySpan{byte}, bool)"/>.
    /// </summary>
    internal static void WriteExact(string path, ReadOnlySpan<byte> content, bool keepOtherOwners) =>
        WriteCore(path, ContentWriter(content, trailingNewline: false), keepOtherOwners);

    /// <summary>
    /// <see cref="WriteExact(string, Action{Stream})"/> with the opt-out given explicitly. See <see cref="Write(string, ReadOnlySpan{byte}, bool)"/>.
    /// </summary>
    internal static void WriteExact(string path, Action<Stream> write, bool keepOtherOwners) =>
        WriteCore(path, write, keepOtherOwners);

    private static bool KeepOtherOwnersFromEnvironment() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(KeepOwnerVariable));

    /// <summary>
    /// The one implementation behind the <c>Write</c> and <c>WriteExact</c> overloads. <paramref name="write"/> writes the content to the
    /// temp file, or to the destination in the in-place fallback.
    /// </summary>
    private static void WriteCore(string path, Action<Stream> write, bool keepOtherOwners)
    {
        string destination = ResolveDestination(Path.GetFullPath(path));
        UnixOwnership.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (!File.Exists(destination))
        {
            Replace(destination, write, replacing: false, mode: null, owner: null);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Replace(destination, write, replacing: true, mode: null, owner: null);
            return;
        }

        UnixOwnership.FileOwnership? existing = UnixOwnership.TryReadOwnership(destination);
        if (existing is not { } file)
        {
            if (OwnedByThisProcess(destination))
            {
                Replace(destination, write, replacing: true, mode: File.GetUnixFileMode(destination), owner: null);
            }
            else
            {
                WriteInPlace(destination, write);
            }

            return;
        }

        if (FileIdentity.TryReadLinkState(destination) is { Links: > 1 } && TryWriteLinked(destination, write))
        {
            return;
        }

        uint euid = LinuxNative.GetEffectiveUserId();
        bool root = euid == 0;
        if (!root && euid != file.Uid)
        {
            if (keepOtherOwners)
            {
                WriteInPlace(destination, write);
                return;
            }

            VerifyWritable(destination);
        }

        // A root save gives the file's own owner the file. Otherwise uint.MaxValue keeps the temp file's owner, the saving user.
        uint uid = root ? file.Uid : uint.MaxValue;
        Replace(destination, write, replacing: true, mode: ReplacementMode(file.Mode, file.Uid, euid), owner: (uid, file.Gid));
    }

    /// <summary>
    /// The mode of the file that replaces one of mode <paramref name="mode"/> owned by <paramref name="fileUid"/>. A process that is not
    /// root and does not own the file ends up owning the replacement, which must then not run as that user.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    internal static UnixFileMode ReplacementMode(UnixFileMode mode, uint fileUid, uint euid) =>
        euid == 0 || euid == fileUid ? mode : mode & ~UnixFileMode.SetUser;

    /// <summary>
    /// Replaces <paramref name="destination"/> through a temp file, or writes it in place when the temp file cannot be given the
    /// owner or the rename is denied. A null <paramref name="owner"/> leaves the temp file owned by the saving user.
    /// </summary>
    private static void Replace(string destination, Action<Stream> write, bool replacing, UnixFileMode? mode, (uint Uid, uint Gid)? owner)
    {
        if (!TryReplaceFile(destination, write, replacing, mode, owner))
        {
            WriteInPlace(destination, write);
        }
    }

    /// <summary>
    /// Writes the temp file and renames it over the destination. Returns false, having deleted the temp file, when the owner cannot
    /// or the ACL cannot be set, or when <paramref name="replacing"/> is true and the temp file cannot be created or renamed for lack of permission.
    /// </summary>
    private static bool TryReplaceFile(string destination, Action<Stream> write, bool replacing, UnixFileMode? mode, (uint Uid, uint Gid)? owner)
    {
        string tempPath = "";
        bool created = false;
        bool keepTemp = false;
        bool writingContent = false;
        try
        {
            using (FileStream stream = CreateTempFile(Path.GetDirectoryName(destination)!, mode, out tempPath))
            {
                created = true;
                if (!replacing)
                {
                    // A new file: best effort, and its failure is not a reason to stop saving.
                    UnixOwnership.GiveNewFileAway(stream.SafeFileHandle, Path.GetDirectoryName(destination)!);
                }

                if (owner is { } o && !OperatingSystem.IsWindows() && !UnixOwnership.TryChangeOwner(stream.SafeFileHandle, o.Uid, o.Gid))
                {
                    return false;
                }

                if (replacing && OperatingSystem.IsLinux())
                {
                    // Before the ACL, which may take away the write access that setting an attribute needs.
                    UnixAttributes.CopyOthers(destination, stream.SafeFileHandle);
                    if (!UnixAttributes.TryCopyAcl(destination, stream.SafeFileHandle))
                    {
                        return false;
                    }
                }

                // After the chown, which clears setuid and setgid for a non-root user.
                if (!OperatingSystem.IsWindows() && mode is UnixFileMode unixMode)
                {
                    UnixAttributes.SetMode(stream.SafeFileHandle, unixMode);
                }

                writingContent = true;
                WriteContent(stream, write);
                writingContent = false;

                // The write above clears setuid and setgid again for a non-root user, so the mode is set once more. The buffered bytes
                // go to the file first, so that no write can follow this chmod.
                stream.Flush();
                if (!OperatingSystem.IsWindows() && mode is UnixFileMode writtenMode)
                {
                    UnixAttributes.SetMode(stream.SafeFileHandle, writtenMode);
                }

                stream.Flush(flushToDisk: true);
            }

            if (OperatingSystem.IsWindows() && replacing)
            {
                try
                {
                    File.Replace(tempPath, destination, destinationBackupFileName: null);
                }
                catch (IOException error)
                {
                    // Set before recovering: a failed recovery must keep the temp file, and a recovered one is no longer there to delete.
                    keepTemp = IsUnableToMoveReplacement(error);
                    RecoverFromFailedReplace(error, tempPath, destination);
                }
            }
            else
            {
                File.Move(tempPath, destination, overwrite: true);
            }

            return true;
        }
        // An UnauthorizedAccessException thrown by the caller's content writer is not a denied temp file: it propagates, so that the
        // in-place fallback does not run the writer a second time over the destination.
        catch (UnauthorizedAccessException) when (replacing && !writingContent)
        {
            return false;
        }
        catch (IOException error) when (replacing && !writingContent && !OperatingSystem.IsWindows() && error.HResult == Enotsup)
        {
            return false;
        }
        finally
        {
            if (created && !keepTemp)
            {
                DeleteQuietly(tempPath);
            }
        }
    }

    /// <summary>ERROR_UNABLE_TO_MOVE_REPLACEMENT: File.Replace removed the destination but could not move the replacement into its place.</summary>
    private const int ErrorUnableToMoveReplacement = 1176;

    /// <summary>
    /// Completes a save whose <c>File.Replace</c> failed on Windows. Replace is called without a backup file, so after error 1176 the
    /// destination is already gone and the new content exists only at <paramref name="tempPath"/>. The temp file is moved into place
    /// then. When that is not possible, the temp file is kept and an <see cref="IOException"/> names it. Any other error, or 1176 with
    /// no temp file to save, is rethrown unchanged. Returns normally only when the save is complete.
    /// </summary>
    internal static void RecoverFromFailedReplace(IOException error, string tempPath, string destination)
    {
        if (!IsUnableToMoveReplacement(error) || !File.Exists(tempPath))
        {
            ExceptionDispatchInfo.Throw(error);
        }

        Exception cause = error;
        if (!Path.Exists(destination))
        {
            try
            {
                File.Move(tempPath, destination);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                cause = ex;
            }
        }

        throw new IOException(
            $"The save to '{destination}' failed, and the new content could not be moved into its place. The new content is kept in '{tempPath}'.",
            cause);
    }

    /// <summary>True when the error is ERROR_UNABLE_TO_MOVE_REPLACEMENT (1176), the low 16 bits of the Win32 error in its HRESULT.</summary>
    internal static bool IsUnableToMoveReplacement(IOException error) => (error.HResult & 0xFFFF) == ErrorUnableToMoveReplacement;

    /// <summary>
    /// Overwrites the existing file's content through the file itself, so its identity, owner and permissions are kept. Not atomic:
    /// a failure part way leaves it partly written. The content is written before the file is shortened, so it is never empty.
    /// </summary>
    private static void WriteInPlace(string destination, Action<Stream> write)
    {
        UnixFileMode? ownedMode = OperatingSystem.IsWindows() ? null : ModeIfOwned(destination);
        using FileStream stream = OpenInPlace(destination);
        WriteOpen(stream, write, ownedMode);
    }

    private static FileStream OpenInPlace(string destination) => new(destination, FileMode.Open, FileAccess.Write, FileShare.Read);

    /// <summary>Writes the open destination for <see cref="WriteInPlace"/>.</summary>
    private static void WriteOpen(FileStream stream, Action<Stream> write, UnixFileMode? ownedMode)
    {
        WriteContent(stream, write);
        stream.SetLength(stream.Position);

        // A write or truncate by a non-root user clears setuid and setgid, so the mode is restored on the handle. Best effort: a failure
        // is ignored, and the content is already written.
        if (!OperatingSystem.IsWindows() && ownedMode is UnixFileMode mode)
        {
            try
            {
                File.SetUnixFileMode(stream.SafeFileHandle, mode);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left as the write left it.
            }
        }

        stream.Flush(flushToDisk: true);
    }

    /// <summary>A test hook: called when the copy into a destination with hard links has written its first bytes.</summary>
    internal static readonly AsyncLocal<Action?> LinkedCopyStarted = new();

    private const int ETxtBusy = 26;

    /// <summary>
    /// Saves a destination that has hard links: in place, so that the names stay one file, but only from a complete copy of the new
    /// content on the disk. Returns false, having done nothing, when the destination cannot be opened for writing, so that the caller
    /// decides as for any file.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static bool TryWriteLinked(string destination, Action<Stream> write)
    {
        try
        {
            VerifyWritable(destination);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException { HResult: ETxtBusy })
        {
            return false;
        }

        string folder = Path.GetDirectoryName(destination)!;
        FileStream content;
        string tempPath;
        try
        {
            content = CreateTempFile(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite, out tempPath, FileAccess.ReadWrite);
        }
        catch (UnauthorizedAccessException)
        {
            WriteInPlace(destination, write); // the folder is not writable
            return true;
        }

        bool keepTemp = false;
        try
        {
            using (content)
            {
                UnixOwnership.GiveNewFileAway(content.SafeFileHandle, folder);
                WriteContent(content, write);
                content.Flush(flushToDisk: true);
                FileJobRun.FlushFolder(folder); // the temp file's name too, before the destination changes
                content.Position = 0;

                UnixFileMode? ownedMode = ModeIfOwned(destination);
                using FileStream stream = OpenInPlace(destination);
                keepTemp = true;
                try
                {
                    WriteOpen(stream, target => CopyInto(content, target), ownedMode);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    throw new IOException(
                        $"The save to '{destination}' failed while it was being written, so the file may be damaged. The complete new content is kept in '{tempPath}'.",
                        ex);
                }

                keepTemp = false;
            }

            return true;
        }
        finally
        {
            if (!keepTemp)
            {
                DeleteQuietly(tempPath);
            }
        }

        static void CopyInto(Stream from, Stream to)
        {
            byte[] buffer = new byte[64 * 1024];
            for (int read; (read = from.Read(buffer)) > 0;)
            {
                to.Write(buffer, 0, read);
                LinkedCopyStarted.Value?.Invoke();
            }
        }
    }

    /// <summary>Writes the content to the stream with the caller's writer.</summary>
    private static void WriteContent(Stream stream, Action<Stream> write) => write(stream);

    /// <summary>
    /// The writer for a span: a copy of the content, written, then a single '\n' when <paramref name="trailingNewline"/> is true. A span
    /// cannot be captured by a lambda, so the bytes are copied once.
    /// </summary>
    private static Action<Stream> ContentWriter(ReadOnlySpan<byte> content, bool trailingNewline)
    {
        byte[] bytes = content.ToArray();
        return stream =>
        {
            stream.Write(bytes);
            if (trailingNewline)
            {
                stream.WriteByte((byte)'\n');
            }
        };
    }

    /// <summary>The mode of the file when this process owns it, otherwise null. Unix only.</summary>
    [UnsupportedOSPlatform("windows")]
    private static UnixFileMode? ModeIfOwned(string file)
    {
        if (UnixOwnership.TryReadOwnership(file) is { } existing)
        {
            return existing.Uid == LinuxNative.GetEffectiveUserId() ? existing.Mode : null;
        }

        return OwnedByThisProcess(file) ? File.GetUnixFileMode(file) : null;
    }

    /// <summary>Opens the file for writing without changing it, so that a file this process cannot write is never replaced.</summary>
    private static void VerifyWritable(string file)
    {
        new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose();
    }

    /// <summary>
    /// Fallback where statx is unavailable: whether this process owns the file, shown by the fact that only the owner (or root) may
    /// set the mode it already has. Never called on Windows.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static bool OwnedByThisProcess(string file)
    {
        try
        {
            File.SetUnixFileMode(file, File.GetUnixFileMode(file));
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DeleteQuietly(string file)
    {
        try
        {
            File.Delete(file); // no error when it does not exist
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind: the save's own outcome is what is reported.
        }
    }

    // A path that is not a link is returned unchanged. A link is resolved to its final target, which is what gets replaced. The walk is
    // strict, so a link through a missing or non-directory component is an error here, as opening it would be.
    private static string ResolveDestination(string fullPath)
    {
        var link = new FileInfo(fullPath);
        if (link.LinkTarget is null)
        {
            return fullPath;
        }

        string final = PhysicalPath.ResolveExisting(fullPath);
        if (!File.Exists(final))
        {
            throw new IOException($"Cannot save '{fullPath}': it is a symbolic link to '{final}', which does not exist.");
        }

        return final;
    }

    /// <summary>
    /// Creates the temp file under a new name in <paramref name="folder"/>, trying another name when one is taken. On Unix, when a mode
    /// will be applied by the caller on the open handle, the file is created for its owner alone.
    /// </summary>
    private static FileStream CreateTempFile(string folder, UnixFileMode? mode, out string tempPath, FileAccess access = FileAccess.Write)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = access, Share = FileShare.None };
        if (!OperatingSystem.IsWindows() && mode is not null)
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        for (int attempt = 1; ; attempt++)
        {
            string name = TempName.Value?.Invoke() ?? ".termex-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            tempPath = Path.Combine(folder, name);
            try
            {
                return new FileStream(tempPath, options);
            }
            catch (IOException) when (attempt < MaxTempNames && Path.Exists(tempPath))
            {
                // Taken: another name.
            }
        }
    }
}
