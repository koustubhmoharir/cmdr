using System.Runtime.InteropServices;
using System.Text;
using Shared.Core;

namespace Cleanup.Core;

/// <summary>
/// The paths that running processes use: their current folders, programs, open files and mapped files, read from a proc root (<c>/proc</c>
/// in use, a fake one in tests). The table is read once, when it is first asked; a process of the current
/// user that cannot be read makes every answer that finds nothing <see cref="InUseAnswer.Unknown"/> rather than <see cref="InUseAnswer.No"/>.
/// Processes of other users, such as root's, can never be read, so they are only counted, for the screen to say so. As root every process
/// can be expected to be read, so one that cannot makes the answers unknown, whoever owns it.
/// </summary>
internal sealed class ProcessPaths(string procRoot, Func<string, string?>? ownerOf = null, bool everyProcessCounts = false)
{
    private const string DeletedSuffix = " (deleted)";
    private const int MaxLinkLength = 4096;
    private const int NoSuchFile = 2;
    private const int NoSuchProcess = 3;
    private const int NotALink = 22;

    private readonly object _lock = new();
    private HashSet<string>? _paths;
    private int _unreadable;
    private int _otherUsers;

    /// <summary>Whether a process uses the path, or anything below it.</summary>
    public InUseAnswer Check(string path)
    {
        if (Snapshot().Contains(Path.TrimEndingDirectorySeparator(path)))
        {
            return InUseAnswer.Yes;
        }

        return _unreadable > 0 ? InUseAnswer.Unknown : InUseAnswer.No;
    }

    /// <summary>The number of processes of other users, whose paths could not be read.</summary>
    public int OtherUsersCount
    {
        get
        {
            Snapshot();
            return _otherUsers;
        }
    }

    /// <summary>The number of processes that make an answer unknown: those of the current user, and as root any, that could not be read.</summary>
    public int UnreadableCount
    {
        get
        {
            Snapshot();
            return _unreadable;
        }
    }

    // The paths in use and every folder above each, so that a look-up answers for the path and for anything in it.
    private HashSet<string> Snapshot()
    {
        lock (_lock)
        {
            if (_paths is not null)
            {
                return _paths;
            }

            var paths = new List<string>();
            if (!Directory.Exists(procRoot))
            {
                _unreadable = 1; // without a process table nothing can be said to be free
                return _paths = [];
            }

            foreach (string process in Directory.EnumerateDirectories(procRoot))
            {
                if (!IsProcessId(Path.GetFileName(process)))
                {
                    continue;
                }

                if (!ReadProcess(process, paths))
                {
                    if (!everyProcessCounts && IsOfAnotherUser(process))
                    {
                        _otherUsers++;
                    }
                    else
                    {
                        _unreadable++;
                    }
                }
            }

            var withParents = new HashSet<string>(PathComparison.Comparer);
            foreach (string path in paths)
            {
                for (string? current = path; current is not null && withParents.Add(current); current = Path.GetDirectoryName(current))
                {
                }
            }

            return _paths = withParents;
        }
    }

    // A process that cannot be told is taken for the user's own, which refuses.
    private bool IsOfAnotherUser(string process)
    {
        try
        {
            return (ownerOf ?? TreeUsage.OwnerOf)(process) is { } owner && owner != TreeUsage.CurrentOwner;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Adds the paths of one process. Returns false when one of its parts could not be read. A process that ended meanwhile is not a failure:
    /// its folder is gone, and so are its links.
    /// </summary>
    private static bool ReadProcess(string process, List<string> paths)
    {
        try
        {
            AddLink(Path.Combine(process, "cwd"), paths);
            AddLink(Path.Combine(process, "exe"), paths);

            foreach (string fd in EntriesOf(Path.Combine(process, "fd")))
            {
                AddLink(fd, paths);
            }

            foreach (string line in LinesOf(Path.Combine(process, "maps")))
            {
                AddMapping(line, paths);
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>The entries of a folder of a process; none when the folder is gone. Rights that do not allow listing it throw.</summary>
    private static List<string> EntriesOf(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).ToList();
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return [];
        }
    }

    /// <summary>The lines of a file of a process; none when the file is gone. Rights that do not allow reading it throw.</summary>
    private static List<string> LinesOf(string file)
    {
        try
        {
            return File.ReadAllLines(file).ToList();
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return [];
        }
    }

    /// <summary>A link of the proc file system: a folder, a program or an open file. Links that are not paths (sockets, pipes) are skipped.</summary>
    private static void AddLink(string link, List<string> paths)
    {
        string? target = ReadLinkTarget(link);
        if (target is not null)
        {
            Add(target, paths);
        }
    }

    /// <summary>
    /// The target of a link. Null when the link is gone or is not a link. A link that the rights do not allow to read, or whose target is too long
    /// to be read whole, throws, so that the process counts as unreadable.
    /// </summary>
    private static string? ReadLinkTarget(string link)
    {
        byte[] buffer = new byte[MaxLinkLength];
        nint length = ReadLink(link, buffer, buffer.Length);
        if (length >= 0 && length < buffer.Length)
        {
            return Encoding.UTF8.GetString(buffer, 0, (int)length);
        }

        if (length >= 0)
        {
            throw new UnauthorizedAccessException($"The link {link} is too long to be read.");
        }

        int error = Marshal.GetLastPInvokeError();
        return error is NoSuchFile or NoSuchProcess or NotALink
            ? null
            : throw new UnauthorizedAccessException($"The link {link} cannot be read (error {error}).");
    }

    /// <summary>A line of <c>maps</c>: address, permissions, offset, device, inode, then the path, which may hold spaces.</summary>
    private static void AddMapping(string line, List<string> paths)
    {
        string[] parts = line.Split(' ', 6, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 6)
        {
            Add(parts[5].TrimStart(), paths);
        }
    }

    private static void Add(string target, List<string> paths)
    {
        if (target.EndsWith(DeletedSuffix, StringComparison.Ordinal))
        {
            target = target[..^DeletedSuffix.Length];
        }

        if (Path.IsPathFullyQualified(target))
        {
            paths.Add(target);
        }
    }

    private static bool IsProcessId(string name) => name.Length > 0 && name.All(char.IsAsciiDigit);

    // DllImport rather than LibraryImport: this project does not allow unsafe code.
    [DllImport("libc", EntryPoint = "readlink", SetLastError = true)]
    private static extern nint ReadLink(string path, byte[] buffer, nint size);
}
