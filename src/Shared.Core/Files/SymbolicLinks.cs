using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>Whether a path is a symbolic link, and whether it leads anywhere.</summary>
public enum EntryLink
{
    /// <summary>Not a link, or it cannot be read whether it is one.</summary>
    None,

    /// <summary>A link whose target exists, or cannot be looked at.</summary>
    Link,

    /// <summary>A link whose target does not exist, or whose links form a loop.</summary>
    Broken,
}

/// <summary>
/// What a symbolic link is and where it leads, for what a user is shown. A link is a path that <see cref="FileSystemInfo.LinkTarget"/> gives a
/// target for, so a reparse point of another kind, such as a cloud placeholder, is not one. Nothing here throws for a path that cannot be read.
/// </summary>
public static class SymbolicLinks
{
    private const int AtFdcwd = -100;
    private const uint StatxType = 0x1; // STATX_TYPE
    private const int Enoent = 2;
    private const int Enotdir = 20;
    private const int Enosys = 38;
    private const int Eloop = 40;

    /// <summary>The kind of link at a path. A link that cannot be followed for lack of permission is <see cref="EntryLink.Link"/>, not broken.</summary>
    /// <param name="path">The path, whose last part is not followed.</param>
    public static EntryLink KindOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (ImmediateTarget(path) is null)
        {
            return EntryLink.None;
        }

        return IsBroken(path) ? EntryLink.Broken : EntryLink.Link;
    }

    /// <summary>
    /// The full path of what a link leads to, to the end of a chain, with <c>..</c> resolved as the file system does (see
    /// <see cref="PhysicalPath.Resolve"/>). The target need not exist. When it cannot be resolved, as in a loop, the link's own target, made absolute
    /// against the link's folder. Null when the path is not a link.
    /// </summary>
    /// <param name="path">The path of the link.</param>
    public static string? TargetOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (ImmediateTarget(path) is not { } immediate)
        {
            return null;
        }

        try
        {
            string full = Path.GetFullPath(path);
            try
            {
                return PhysicalPath.Resolve(full);
            }
            catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
            {
                return Path.GetFullPath(immediate, Path.GetDirectoryName(full) ?? full);
            }
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return immediate;
        }
    }

    /// <summary>Whether the links from a path lead back into themselves, so that they reach no target.</summary>
    /// <param name="path">The path of the link.</param>
    public static bool IsLoop(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            PhysicalPath.Resolve(Path.GetFullPath(path));
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }

    // The text the link holds, or null when the path is not a link or cannot be read.
    private static string? ImmediateTarget(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }

    // On Linux the error of a statx that follows the links tells a missing target from one that may not be looked at, which File.Exists does not:
    // it is true for a broken link.
    private static bool IsBroken(string path)
    {
        if (OperatingSystem.IsLinux() && !path.Contains('\0'))
        {
            try
            {
                if (LinuxNative.Statx(AtFdcwd, path, flags: 0, StatxType, out _) == 0)
                {
                    return false;
                }

                int errno = Marshal.GetLastPInvokeError();
                if (errno != Enosys)
                {
                    return errno is Enoent or Enotdir or Eloop;
                }
            }
            catch (EntryPointNotFoundException)
            {
                // Without statx the target is looked for by its own path.
            }
        }

        // The path of the link itself "exists" when its target does not, so the resolved target is asked for.
        try
        {
            return !Path.Exists(PhysicalPath.Resolve(Path.GetFullPath(path)));
        }
        catch (IOException)
        {
            return true;
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return false;
        }
    }
}
