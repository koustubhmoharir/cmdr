using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>What a path names, read without following a link. A link to a folder is a link, so a walk never enters it.</summary>
internal enum EntryKind
{
    /// <summary>Nothing is at the path. A broken link is not missing: it is a link.</summary>
    Missing,

    Link,

    Folder,

    File,

    /// <summary>A FIFO, socket or device. Opening one can block forever, so it is never read.</summary>
    Special,
}

/// <summary>Reads what a path names, and compares paths, for <see cref="FileJob"/>.</summary>
internal static class FileEntry
{
    private const int AtFdcwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const uint StatxTypeAndMode = 0x1 | 0x2; // STATX_TYPE | STATX_MODE
    private const uint StatxBasicStats = 0x7ff; // STATX_BASIC_STATS
    private const uint SIfmt = 0xF000;
    private const uint SIfdir = 0x4000;
    private const uint SIfreg = 0x8000;
    private const uint SIflnk = 0xA000;
    private const int Enoent = 2;
    private const int Enotdir = 20;
    private const int Enosys = 38;

    /// <summary>
    /// What the path names. On Linux the kind comes from statx with no-follow before anything is opened, which is what keeps a FIFO from
    /// blocking the job. Elsewhere it comes from the .NET file system calls.
    /// </summary>
    /// <exception cref="IOException">The entry cannot be read.</exception>
    /// <exception cref="ArgumentException">The path contains a NUL character, which a native call would cut short.</exception>
    internal static EntryKind Kind(string path)
    {
        RejectNul(path);
        return OperatingSystem.IsLinux() ? LinuxKind(path) : GenericKind(path);
    }

    /// <summary>
    /// True when both paths name entries on one file system, so that a rename can move one to the other. Unknown devices are not the same.
    /// </summary>
    /// <exception cref="IOException">A device cannot be read on Linux.</exception>
    internal static bool SameDevice(string first, string second)
    {
        if (OperatingSystem.IsLinux())
        {
            long? device = LinuxDevice(first);
            return device is not null && device == LinuxDevice(second);
        }

        return string.Equals(Path.GetPathRoot(first), Path.GetPathRoot(second), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether two paths are the same path, under the file system's case rule.</summary>
    internal static bool Same(string first, string second) => PathComparison.Comparer.Equals(first, second);

    /// <summary>Whether <paramref name="child"/> is <paramref name="parent"/> or lies below it, by its text.</summary>
    internal static bool IsInside(string child, string parent)
    {
        if (Same(child, parent))
        {
            return true;
        }

        string prefix = parent.EndsWith(Path.DirectorySeparatorChar) ? parent : parent + Path.DirectorySeparatorChar;
        return child.Length > prefix.Length && Same(child[..prefix.Length], prefix);
    }

    private static EntryKind LinuxKind(string path)
    {
        LinuxNative.StatxBuffer buffer;
        int result;
        try
        {
            result = LinuxNative.Statx(AtFdcwd, path, AtSymlinkNofollow, StatxTypeAndMode, out buffer);
        }
        catch (EntryPointNotFoundException)
        {
            return GenericKind(path);
        }

        if (result != 0)
        {
            int errno = Marshal.GetLastPInvokeError();
            return errno switch
            {
                Enoent or Enotdir => EntryKind.Missing,
                Enosys => GenericKind(path),
                _ => throw new IOException($"Cannot read '{path}': {Marshal.GetPInvokeErrorMessage(errno)}", errno),
            };
        }

        return (buffer.Mode & SIfmt) switch
        {
            SIflnk => EntryKind.Link,
            SIfdir => EntryKind.Folder,
            SIfreg => EntryKind.File,
            _ => EntryKind.Special,
        };
    }

    /// <summary>
    /// The device that the entry at <paramref name="path"/> is on, read without following a link. Null where the device cannot be read
    /// (on Linux without statx, and on other systems).
    /// </summary>
    /// <exception cref="IOException">The entry cannot be read on Linux.</exception>
    internal static long? Device(string path) => OperatingSystem.IsLinux() ? LinuxDevice(path) : null;

    private static long? LinuxDevice(string path)
    {
        RejectNul(path);
        LinuxNative.StatxBuffer buffer;
        int result;
        try
        {
            result = LinuxNative.Statx(AtFdcwd, path, AtSymlinkNofollow, StatxBasicStats, out buffer);
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }

        if (result != 0)
        {
            int errno = Marshal.GetLastPInvokeError();
            throw new IOException($"Cannot read '{path}': {Marshal.GetPInvokeErrorMessage(errno)}", errno);
        }

        return ((long)buffer.DevMajor << 32) | buffer.DevMinor;
    }

    /// <summary>
    /// Windows, and Linux without statx: a link is a symbolic link or, for a folder, any reparse point, such as a junction.
    /// NOT VERIFIED ON WINDOWS for the junction case: written without a Windows machine to run it on.
    /// </summary>
    private static EntryKind GenericKind(string path)
    {
        var info = new FileInfo(path);
        bool link = info.LinkTarget is not null;
        if (Directory.Exists(path))
        {
            return link || HasReparseAttribute(info) ? EntryKind.Link : EntryKind.Folder;
        }

        if (File.Exists(path))
        {
            return link ? EntryKind.Link : EntryKind.File;
        }

        return link ? EntryKind.Link : EntryKind.Missing;
    }

    private static bool HasReparseAttribute(FileInfo info)
    {
        try
        {
            return (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private static void RejectNul(string path)
    {
        if (path.Contains('\0'))
        {
            throw new ArgumentException("The path contains a NUL character.", nameof(path));
        }
    }
}
