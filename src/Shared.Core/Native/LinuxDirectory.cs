using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>
/// The libc calls that a content search and a deletion by folder handles use on 64-bit Linux: a folder is listed with <c>opendir</c>, <c>readdir</c> and
/// <c>closedir</c>, which give each entry's kind in <c>d_type</c>, and a file is read with <c>open</c>, <c>pread</c> and <c>close</c>.
/// Paths are null-terminated UTF-8 byte arrays, so a name that is not valid UTF-8 can still be opened.
/// </summary>
/// <remarks>
/// <para>
/// The <c>struct dirent</c> layout is the one of glibc and musl on 64-bit systems: <c>d_ino</c> (8 bytes), <c>d_off</c> (8 bytes),
/// <c>d_reclen</c> (2 bytes), <c>d_type</c> (1 byte) at offset 18, and the NUL-terminated <c>d_name</c> at offset 19. Only the 64-bit
/// layout is used: <see cref="ContentWalkLinux"/> is chosen only in a 64-bit process.
/// </para>
/// <para>
/// The value of <c>O_NOFOLLOW</c> depends on the CPU: 0x20000 on x86 and x86-64, and 0x8000 on the generic layout that ARM64 and the
/// others use. Only x86-64 has been run here; the other values are NOT VERIFIED.
/// </para>
/// </remarks>
internal static unsafe partial class LinuxDirectory
{
    /// <summary>The offset of <c>d_type</c> in a <c>struct dirent</c>.</summary>
    internal const int DirentTypeOffset = 18;

    /// <summary>The offset of <c>d_name</c> in a <c>struct dirent</c>.</summary>
    internal const int DirentNameOffset = 19;

    /// <summary>The <c>d_type</c> of an entry whose kind the file system did not record. Its kind then comes from <c>statx</c>.</summary>
    internal const byte DtUnknown = 0;

    /// <summary>The <c>d_type</c> of a folder.</summary>
    internal const byte DtDir = 4;

    /// <summary>The <c>d_type</c> of a regular file.</summary>
    internal const byte DtReg = 8;

    /// <summary>The mask of the file type bits in a <c>st_mode</c> (<c>S_IFMT</c>).</summary>
    internal const int ModeTypeMask = 0xF000;

    /// <summary>The file type of a regular file in a <c>st_mode</c> (<c>S_IFREG</c>).</summary>
    internal const int ModeRegular = 0x8000;

    /// <summary>The file type of a folder in a <c>st_mode</c> (<c>S_IFDIR</c>).</summary>
    internal const int ModeDirectory = 0x4000;

    private const int OReadOnly = 0;
    private const int ONonblock = 0x800;
    private const int OCloexec = 0x80000;
    private const int AtFdCwd = -100;
    private const int AtSymlinkNoFollow = 0x100;
    private const uint StatxTypeMask = 0x1; // STATX_TYPE: the file type bits of the mode
    private const int EIntr = 4;
    private const int AtRemoveDirectory = 0x200;
    private const int AtEmptyPath = 0x1000;
    private const int OPath = 0x200000; // O_PATH, the same on x86 and ARM64
    private const int FDuplicateCloexec = 1030; // F_DUPFD_CLOEXEC

    /// <summary>The <c>O_NOFOLLOW</c> flag of this CPU.</summary>
    private static int NoFollowFlag => RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86 ? 0x20000 : 0x8000;

    /// <summary>The <c>O_DIRECTORY</c> flag of this CPU.</summary>
    private static int DirectoryFlag => RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86 ? 0x10000 : 0x4000;

    // The calls below work on a folder's handle and a name in it, so that what they act on cannot be led elsewhere by a change of a path
    // above it. Each returns -1 with the error number on failure.

    /// <summary>
    /// Opens the folder of a name in an open folder, never through a link: a link, or anything but a folder, fails with ENOTDIR. A handle
    /// that is not <paramref name="readable"/> needs only the right to pass through the folder, and cannot list it.
    /// </summary>
    internal static int OpenFolderAt(int folder, string name, bool readable, out int error)
    {
        int flags = (readable ? OReadOnly : OPath) | DirectoryFlag | NoFollowFlag | OCloexec;
        return Retry(() => OpenAtNative(folder, name, flags), out error);
    }

    /// <summary>Opens the root folder for passing through.</summary>
    internal static int OpenRoot(out int error) => OpenFolderAt(AtFdCwd, "/", readable: false, out error);

    /// <summary>Opens the parent of an open folder, for passing through.</summary>
    internal static int OpenParentFolder(int folder, out int error) =>
        Retry(() => OpenAtNative(folder, "..", OPath | DirectoryFlag | OCloexec), out error);

    /// <summary>Reads an entry of an open folder without following a link, or the folder itself when the name is empty. 0 on success.</summary>
    internal static int StatAt(int folder, string name, uint mask, out LinuxNative.StatxBuffer buffer, out int error)
    {
        int flags = name.Length == 0 ? AtEmptyPath : AtSymlinkNoFollow;
        int result = LinuxNative.Statx(folder, name, flags, mask, out buffer);
        error = result == 0 ? 0 : Marshal.GetLastPInvokeError();
        return result;
    }

    /// <summary>Removes a name from an open folder: an empty folder, or anything else, a link as a link. 0 on success.</summary>
    internal static int RemoveAt(int folder, string name, bool isFolder, out int error) =>
        Retry(() => UnlinkAtNative(folder, name, isFolder ? AtRemoveDirectory : 0), out error);

    /// <summary>
    /// The names in a folder that was opened as readable, without <c>.</c> and <c>..</c>. The handle stays open. A name that is not valid
    /// UTF-8 has replacement characters and names nothing, as in a .NET listing.
    /// </summary>
    /// <returns>The names, or null with the error number when the folder cannot be listed.</returns>
    internal static List<string>? ReadNames(int folder, out int error)
    {
        int copy = FcntlNative(folder, FDuplicateCloexec, 0);
        if (copy < 0)
        {
            error = Marshal.GetLastPInvokeError();
            return null;
        }

        nint listing = FdOpenDirectoryNative(copy);
        if (listing == 0)
        {
            error = Marshal.GetLastPInvokeError();
            CloseFile(copy);
            return null;
        }

        try
        {
            var names = new List<string>();
            while (true)
            {
                // The import clears the error number first, so that the end and a failure can be told apart.
                nint entry = ReadEntry(listing);
                if (entry == 0)
                {
                    error = Marshal.GetLastPInvokeError();
                    return error == 0 ? names : null;
                }

                string name = System.Text.Encoding.UTF8.GetString(EntryName(entry));
                if (name is not ("." or ".."))
                {
                    names.Add(name);
                }
            }
        }
        finally
        {
            CloseDirectory(listing);
        }
    }

    private static int Retry(Func<int> call, out int error)
    {
        while (true)
        {
            int result = call();
            error = result >= 0 ? 0 : Marshal.GetLastPInvokeError();
            if (error != EIntr)
            {
                return result;
            }
        }
    }

    /// <summary>
    /// Opens a folder for listing. Returns 0 when it cannot be opened, for example when it is missing or unreadable. The result is
    /// closed with <see cref="CloseDirectory"/>.
    /// </summary>
    /// <param name="path">The folder's path, null-terminated.</param>
    internal static nint OpenDirectory(byte[] path)
    {
        return OpenDirectoryNative(path);
    }

    /// <summary>The next entry of an open folder, or 0 at its end or after an error. The entry is valid until the next call.</summary>
    internal static nint ReadEntry(nint directory)
    {
        return ReadDirectoryNative(directory);
    }

    /// <summary>The <c>d_type</c> of an entry, as <see cref="DtUnknown"/>, <see cref="DtDir"/> or <see cref="DtReg"/> and others.</summary>
    internal static byte EntryType(nint entry)
    {
        return ((byte*)entry)[DirentTypeOffset];
    }

    /// <summary>The name of an entry, as the raw bytes that the file system holds. The span is valid until the next read of the folder.</summary>
    internal static ReadOnlySpan<byte> EntryName(nint entry)
    {
        return MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)entry + DirentNameOffset);
    }

    /// <summary>Closes a folder opened with <see cref="OpenDirectory"/>.</summary>
    internal static void CloseDirectory(nint directory)
    {
        _ = CloseDirectoryNative(directory);
    }

    /// <summary>
    /// The kind bits of an entry's mode, which is the <c>S_IFMT</c> part of <c>st_mode</c>. The entry is not followed when it is a link.
    /// Returns 0 when the entry cannot be read, so it matches no kind.
    /// </summary>
    /// <param name="path">The entry's path, null-terminated.</param>
    internal static int EntryModeType(byte[] path)
    {
        while (true)
        {
            int result = StatxNative(AtFdCwd, path, AtSymlinkNoFollow, StatxTypeMask, out LinuxNative.StatxBuffer buffer);
            if (result == 0)
            {
                return buffer.Mode & ModeTypeMask;
            }

            if (Marshal.GetLastPInvokeError() != EIntr)
            {
                return 0;
            }
        }
    }

    /// <summary>
    /// Opens a file for reading, without following a link and without blocking on a FIFO. Returns -1 when it cannot be opened. The file
    /// descriptor is closed with <see cref="CloseFile"/>.
    /// </summary>
    /// <param name="path">The file's path, null-terminated.</param>
    internal static int OpenFile(byte[] path)
    {
        int flags = OReadOnly | OCloexec | NoFollowFlag | ONonblock;
        while (true)
        {
            int descriptor = OpenNative(path, flags);
            if (descriptor >= 0)
            {
                return descriptor;
            }

            if (Marshal.GetLastPInvokeError() != EIntr)
            {
                return -1;
            }
        }
    }

    /// <summary>
    /// Reads bytes of an open file at an offset, retrying when a signal interrupts the call. Returns the number of bytes read, which is 0
    /// at the end of the file, and also 0 when the read fails.
    /// </summary>
    internal static int ReadAt(int descriptor, Span<byte> buffer, long offset)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        fixed (byte* start = buffer)
        {
            while (true)
            {
                nint count = PReadNative(descriptor, start, buffer.Length, offset);
                if (count >= 0)
                {
                    return (int)count;
                }

                if (Marshal.GetLastPInvokeError() != EIntr)
                {
                    return 0;
                }
            }
        }
    }

    /// <summary>Closes a file descriptor opened with <see cref="OpenFile"/>.</summary>
    internal static void CloseFile(int descriptor)
    {
        _ = CloseNative(descriptor);
    }

    [LibraryImport("libc", EntryPoint = "opendir", SetLastError = true)]
    private static partial nint OpenDirectoryNative(byte[] path);

    [LibraryImport("libc", EntryPoint = "readdir", SetLastError = true)]
    private static partial nint ReadDirectoryNative(nint directory);

    [LibraryImport("libc", EntryPoint = "closedir")]
    private static partial int CloseDirectoryNative(nint directory);

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static partial int StatxNative(int directoryFd, byte[] path, int flags, uint mask, out LinuxNative.StatxBuffer buffer);

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true)]
    private static partial int OpenNative(byte[] path, int flags);

    [LibraryImport("libc", EntryPoint = "pread", SetLastError = true)]
    private static partial nint PReadNative(int descriptor, byte* buffer, nint count, long offset);

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int CloseNative(int descriptor);

    // openat is variadic in C. Without O_CREAT it takes these three arguments.
    [LibraryImport("libc", EntryPoint = "openat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int OpenAtNative(int directoryFd, string path, int flags);

    [LibraryImport("libc", EntryPoint = "unlinkat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int UnlinkAtNative(int directoryFd, string path, int flags);

    [LibraryImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
    private static partial nint FdOpenDirectoryNative(int descriptor);

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static partial int FcntlNative(int descriptor, int command, int argument);
}
