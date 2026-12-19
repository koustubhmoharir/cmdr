using System.Security;
using Shared.Core;

namespace Cleanup.Core.Scan;

/// <summary>The free space of the file system that holds a path.</summary>
/// <param name="Mount">The mount point of the file system, as the system names it.</param>
/// <param name="FreeBytes">The bytes free for the current user.</param>
public sealed record DiskSpaceInfo(string Mount, long FreeBytes);

/// <summary>The free space of the disk that holds a path, which the tab shows before and after a deletion.</summary>
public static class DiskSpace
{
    /// <summary>
    /// The free space and the mount of the file system that holds the path: the mount that is the longest prefix of the path. Null when no
    /// mount holds the path or it cannot be read. It never throws.
    /// </summary>
    public static DiskSpaceInfo? Of(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            DiskSpaceInfo? best = null;
            foreach (DiskSpaceInfo mount in Mounts())
            {
                if (Holds(mount.Mount, full) && (best is null || mount.Mount.Length > best.Mount.Length))
                {
                    best = mount;
                }
            }

            return best;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or SecurityException)
        {
            return null;
        }
    }

    /// <summary>
    /// The ready mounts of the system with their free space, read once, so that a caller that asks about many paths can pass the list to
    /// <see cref="MountOf"/>. It never throws: a drive that cannot be read is left out.
    /// </summary>
    public static IReadOnlyList<DiskSpaceInfo> Mounts()
    {
        var mounts = new List<DiskSpaceInfo>();
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.IsReady)
                    {
                        mounts.Add(new DiskSpaceInfo(drive.RootDirectory.FullName, drive.AvailableFreeSpace));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // A drive that cannot be read is left out.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SecurityException)
        {
            // No drives can be listed: none are returned.
        }

        return mounts;
    }

    /// <summary>
    /// The mount of the list that holds the path: the longest mount that is a prefix of it, or null when none holds it. Pure, so it does not
    /// read the disks. The path is made absolute as <see cref="Of"/> makes it.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="mounts">The mounts, from <see cref="Mounts"/>.</param>
    public static string? MountOf(string path, IReadOnlyList<DiskSpaceInfo> mounts)
    {
        ArgumentNullException.ThrowIfNull(mounts);
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }

        string? best = null;
        foreach (DiskSpaceInfo mount in mounts)
        {
            if (Holds(mount.Mount, full) && (best is null || mount.Mount.Length > best.Length))
            {
                best = mount.Mount;
            }
        }

        return best;
    }

    /// <summary>Whether the mount holds the path: the path is the mount or lies below it.</summary>
    private static bool Holds(string mount, string path)
    {
        StringComparison comparison = PathComparison.Comparer == StringComparer.Ordinal ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string prefix = mount.EndsWith(Path.DirectorySeparatorChar) ? mount : mount + Path.DirectorySeparatorChar; // "/" already ends with one
        return path.Equals(mount, comparison) || path.StartsWith(prefix, comparison);
    }
}
