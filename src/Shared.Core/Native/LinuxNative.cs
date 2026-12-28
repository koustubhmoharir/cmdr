using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Shared.Core;

/// <summary>P/Invoke declarations for libc.</summary>
internal static partial class LinuxNative
{
    /// <summary>Reads a file's metadata by path, following symbolic links. Fails with ENOSYS where the C library lacks statx.</summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Statx(int dirfd, string path, int flags, uint mask, out StatxBuffer buffer);

    /// <summary>Changes the owner and group of an open file. A uid or gid of uint.MaxValue leaves that id unchanged.</summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "fchown", SetLastError = true)]
    internal static partial int FChown(int fd, uint uid, uint gid);

    [LibraryImport("libc", EntryPoint = "geteuid")]
    internal static partial uint GetEffectiveUserId();

    [LibraryImport("libc", EntryPoint = "getegid")]
    internal static partial uint GetEffectiveGroupId();

    /// <summary>
    /// Lists the supplementary groups of the process into <paramref name="list"/>, which must hold <paramref name="size"/> ids.
    /// </summary>
    /// <returns>The number of groups, or -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>, and EINVAL means the list is too small).</returns>
    [LibraryImport("libc", EntryPoint = "getgroups", SetLastError = true)]
    internal static partial int GetGroups(int size, uint[] list);

    /// <summary>
    /// Renames an entry, replacing nothing when <paramref name="flags"/> has RENAME_NOREPLACE (1). A rename across file systems fails with EXDEV
    /// and is never copied here.
    /// </summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "renameat2", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Renameat2(int oldDirectoryFd, string oldPath, int newDirectoryFd, string newPath, uint flags);

    /// <summary>Renames an entry, replacing the new name when it exists. Used where renameat2 is unsupported.</summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "rename", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Rename(string oldPath, string newPath);

    /// <summary>Gives a file a second name. A symbolic link is not followed.</summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Link(string existingPath, string newPath);

    /// <summary>
    /// Opens a folder, never through a link, so that what is then done to the handle is done to that folder. Null when it cannot be
    /// opened (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).
    /// </summary>
    internal static SafeFileHandle? OpenFolderNoFollow(string path)
    {
        const int readOnlyCloseOnExec = 0x80000; // O_RDONLY | O_CLOEXEC

        // O_DIRECTORY | O_NOFOLLOW, whose values depend on the CPU (see LinuxDirectory). Only x86-64 has been run here.
        bool x86 = RuntimeInformation.ProcessArchitecture is Architecture.X64 or Architecture.X86;
        int descriptor = Open(path, readOnlyCloseOnExec | (x86 ? 0x10000 | 0x20000 : 0x4000 | 0x8000));
        return descriptor < 0 ? null : new SafeFileHandle(descriptor, ownsHandle: true);
    }

    /// <summary>Changes the owner and group of a link itself, not its target.</summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "lchown", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int LChown(string path, uint uid, uint gid);

    // Extended attributes: the l forms take a path and do not follow a link, the f forms take a descriptor. A null buffer asks
    // for the size. A failure is -1, with the error in Marshal.GetLastPInvokeError.

    [LibraryImport("libc", EntryPoint = "lgetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint LGetXattr(string path, string name, byte[]? value, nint size);

    [LibraryImport("libc", EntryPoint = "fgetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint FGetXattr(int fd, string name, byte[]? value, nint size);

    [LibraryImport("libc", EntryPoint = "lsetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint LSetXattr(string path, string name, byte[] value, nint size, int flags);

    [LibraryImport("libc", EntryPoint = "fsetxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint FSetXattr(int fd, string name, byte[] value, nint size, int flags);

    [LibraryImport("libc", EntryPoint = "llistxattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint LListXattr(string path, byte[]? list, nint size);

    [LibraryImport("libc", EntryPoint = "flistxattr", SetLastError = true)]
    internal static partial nint FListXattr(int fd, byte[]? list, nint size);

    [LibraryImport("libc", EntryPoint = "lremovexattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint LRemoveXattr(string path, string name);

    [LibraryImport("libc", EntryPoint = "fremovexattr", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint FRemoveXattr(int fd, string name);

    /// <summary>Opens an existing entry. Used for a folder, to flush it. Returns the descriptor, or -1.</summary>
    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Open(string path, int flags);

    /// <summary>Writes the file or folder behind the descriptor to the disk.</summary>
    [LibraryImport("libc", EntryPoint = "fsync", SetLastError = true)]
    internal static partial int FSync(int fd);

    [LibraryImport("libc", EntryPoint = "close")]
    internal static partial int Close(int fd);

    /// <summary>Sets the access and modification times of an entry. With AT_SYMLINK_NOFOLLOW (0x100) a link's own times are set.</summary>
    /// <returns>0 on success, -1 on failure (the error is available from <see cref="Marshal.GetLastPInvokeError"/>).</returns>
    [LibraryImport("libc", EntryPoint = "utimensat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int UtimensAt(int directoryFd, string path, in TimesPair times, int flags);

    /// <summary>The two <c>struct timespec</c> values that <see cref="UtimensAt"/> takes: the access time, then the modification time.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct TimesPair
    {
        public long AccessSeconds;
        public long AccessNanoseconds;
        public long ModifySeconds;
        public long ModifyNanoseconds;
    }

    /// <summary>The leading fields of <c>struct statx</c> (256 bytes, the same layout on every architecture), at their fixed offsets.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    internal struct StatxBuffer
    {
        /// <summary>The fields the kernel filled in (STATX_* bits).</summary>
        [FieldOffset(0)]
        public uint Mask;

        [FieldOffset(20)]
        public uint Uid;

        [FieldOffset(24)]
        public uint Gid;

        [FieldOffset(16)]
        public uint Nlink;

        [FieldOffset(28)]
        public ushort Mode;

        [FieldOffset(32)]
        public ulong Ino;

        /// <summary>The length in bytes.</summary>
        [FieldOffset(40)]
        public ulong Size;

        /// <summary>The allocated blocks, in units of 512 bytes (<c>st_blocks</c>).</summary>
        [FieldOffset(48)]
        public ulong Blocks;

        /// <summary>The change time in seconds (the last change of the inode, which a copy does not reset to the original time).</summary>
        [FieldOffset(96)]
        public long CtimeSec;

        /// <summary>The modification time in seconds.</summary>
        [FieldOffset(112)]
        public long MtimeSec;

        /// <summary>The modification time's nanoseconds.</summary>
        [FieldOffset(120)]
        public uint MtimeNsec;

        /// <summary>The birth time in seconds, when STATX_BTIME is in the mask.</summary>
        [FieldOffset(80)]
        public long BtimeSec;

        /// <summary>The birth time's nanoseconds, when STATX_BTIME is in the mask.</summary>
        [FieldOffset(88)]
        public uint BtimeNsec;

        [FieldOffset(136)]
        public uint DevMajor;

        [FieldOffset(140)]
        public uint DevMinor;
    }

    /// <summary>Looks up a user by id. Returns 0 with a null result when there is no such user, and ERANGE when the buffer is too small.</summary>
    /// <returns>0 on success, otherwise the error number itself (not -1 with errno).</returns>
    [LibraryImport("libc", EntryPoint = "getpwuid_r")]
    internal static partial int GetPasswordEntryById(uint uid, out PasswordEntry entry, nint buffer, nuint length, out nint result);

    /// <summary>Looks up a group by id. Returns 0 with a null result when there is no such group, and ERANGE when the buffer is too small.</summary>
    /// <returns>0 on success, otherwise the error number itself (not -1 with errno).</returns>
    [LibraryImport("libc", EntryPoint = "getgrgid_r")]
    internal static partial int GetGroupEntryById(uint gid, out GroupEntry entry, nint buffer, nuint length, out nint result);

    /// <summary>The fields of <c>struct passwd</c> that are read, at their C layout. The strings are in the caller's buffer.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct PasswordEntry
    {
        /// <summary>The user name, a C string.</summary>
        public nint Name;

        public nint Password;
        public uint Uid;
        public uint Gid;
        public nint Gecos;
        public nint Directory;
        public nint Shell;
    }

    /// <summary>The fields of <c>struct group</c> that are read, at their C layout. The strings are in the caller's buffer.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct GroupEntry
    {
        /// <summary>The group name, a C string.</summary>
        public nint Name;

        public nint Password;
        public uint Gid;
        public nint Members;
    }
}
