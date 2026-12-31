using System.IO.Enumeration;
using System.Security;

namespace Shared.Core;

/// <summary>
/// Lists the entries of one folder. Hidden and system entries are listed too. An unreadable folder is reported as an error rather
/// than as an empty one, and the entries read before a failure are kept.
/// </summary>
/// <remarks>
/// A link is listed as what it points to: a link to a folder is a folder, and a broken link is a file with no size or time. When it cannot be
/// read whether an entry is a link, it is listed as one, so that a walk never descends into something it cannot tell from a loop. An
/// entry whose details cannot be read is still listed, with those details null.
/// </remarks>
public static class FolderListing
{
    private const int MissingItemYear = 1601; // the UTC year .NET reports for a time it cannot read

    /// <summary>Enumerates every entry, hidden and system included, and fails on an unreadable folder rather than skipping it.</summary>
    private static readonly EnumerationOptions AllEntries = new()
    {
        AttributesToSkip = FileAttributes.None,
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    /// <summary>
    /// Reads every entry of <paramref name="folder"/>. Never throws for a folder that is missing, unreadable, or fails part way: the
    /// error is in <see cref="FolderContents.Error"/>.
    /// </summary>
    /// <param name="folder">The folder to read.</param>
    /// <param name="cancellation">Checked before each entry.</param>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public static FolderContents Read(string folder, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(folder);

        var entries = new List<FolderEntry>();
        string shown = folder;
        try
        {
            shown = Path.GetFullPath(folder);
            using IEnumerator<ScannedEntry> scan = Scan(shown).GetEnumerator();
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!scan.MoveNext())
                {
                    break;
                }

                entries.Add(scan.Current.Entry);
            }
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return new FolderContents(shown, entries, ErrorMessage(shown, ex));
        }

        return new FolderContents(shown, entries, null);
    }

    /// <summary>True when the folder exists and its enumeration can begin, so that it can be listed. Never throws for an invalid path.</summary>
    /// <param name="folder">The folder to test.</param>
    public static bool CanRead(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        try
        {
            using IEnumerator<string> names = Names(folder).GetEnumerator();
            names.MoveNext();
            return true;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// The folder when it can be read, otherwise its nearest ancestor that can, otherwise <paramref name="fallback"/> when that can be
    /// read. Null when none can. Used to pick where to show when a folder has gone. Never throws for an invalid path.
    /// </summary>
    /// <param name="folder">The folder that was wanted.</param>
    /// <param name="fallback">The folder to use when no ancestor can be read.</param>
    public static string? NearestReadable(string folder, string fallback)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(fallback);

        string? current = FullPathOrNull(folder);
        while (current is not null)
        {
            if (CanRead(current))
            {
                return current;
            }

            current = Path.GetDirectoryName(current);
        }

        return CanRead(fallback) ? fallback : null;
    }

    /// <summary>
    /// True for the failures that a folder listing reports as a message rather than throwing. Cancellation is not among them.
    /// </summary>
    internal static bool IsExpectedFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SecurityException or ArgumentException or NotSupportedException;

    /// <summary>An entry of a scan, and whether it was wanted. An entry that was not wanted has no details, and is there only for the walk.</summary>
    internal readonly record struct ScannedEntry(FolderEntry Entry, bool Wanted);

    /// <summary>Whether a scan should read the details of an entry, from its name and full path.</summary>
    internal delegate bool WantEntry(ReadOnlySpan<char> name, string fullPath);

    /// <summary>
    /// The entries of a folder, read as they are enumerated. An unreadable folder throws here, and not at the first entry. The kind and the
    /// details come from the enumeration itself where the system provides them there, because asking for each file separately is slow
    /// in a large folder or on a network drive.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <param name="want">Decides which entries get their details. Null reads them for all.</param>
    internal static IEnumerable<ScannedEntry> Scan(string folder, WantEntry? want = null) =>
        new FileSystemEnumerable<ScannedEntry>(
            folder,
            (ref FileSystemEntry item) =>
            {
                string path = item.ToFullPath();
                bool wanted = want is null || want(item.FileName, path);
                return new ScannedEntry(Describe(ref item, path, wanted), wanted);
            },
            AllEntries);

    /// <summary>The names in a folder, hidden and system entries included, without reading anything about the entries.</summary>
    internal static IEnumerable<string> Names(string folder) =>
        new FileSystemEnumerable<string>(folder, (ref FileSystemEntry item) => item.FileName.ToString(), AllEntries);

    /// <summary>
    /// The names and kinds of the entries in a folder, sorted by name in ordinal order as <see cref="Names"/> is. The kind comes from the
    /// enumeration's attributes, without a call per entry: a folder is <see cref="EntryKind.Folder"/>, a folder with the reparse-point
    /// attribute is <see cref="EntryKind.Link"/>, and anything else is <see cref="EntryKind.File"/>. Only meaningful on Windows, where
    /// the attributes say what a link is; an entry whose attributes cannot be read gets <see cref="FileEntry.Kind"/> instead.
    /// NOT VERIFIED ON WINDOWS: written without a Windows machine to run it on.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <exception cref="IOException">The folder cannot be read.</exception>
    internal static List<(string Name, EntryKind Kind)> Kinds(string folder)
    {
        var entries = new FileSystemEnumerable<(string Name, EntryKind Kind)>(
            folder,
            (ref FileSystemEntry item) => KindOf(ref item),
            AllEntries);
        return entries.OrderBy(entry => entry.Name, StringComparer.Ordinal).ToList();
    }

    private static (string Name, EntryKind Kind) KindOf(ref FileSystemEntry item)
    {
        string name = item.FileName.ToString();
        try
        {
            if (!item.IsDirectory)
            {
                return (name, EntryKind.File);
            }

            bool reparsePoint = (item.Attributes & FileAttributes.ReparsePoint) != 0;
            return (name, reparsePoint ? EntryKind.Link : EntryKind.Folder);
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return (name, KindOrFile(item.ToFullPath()));
        }
    }

    // The kind read by itself. An entry that cannot be read either is a leaf to the delete, which then reports its own failure, so that one
    // entry does not fail the listing of its whole folder.
    private static EntryKind KindOrFile(string path)
    {
        try
        {
            return FileEntry.Kind(path);
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return EntryKind.File;
        }
    }

    private static FolderEntry Describe(ref FileSystemEntry item, string path, bool withDetails)
    {
        bool isFolder = IsFolder(ref item);

        // Only a folder that may be walked needs this when the entry is not wanted.
        bool isReparsePoint = (withDetails || isFolder) && IsReparsePoint(ref item);
        long? size = null;
        DateTime? modified = null;
        EntryLink link = EntryLink.None;
        if (withDetails && isReparsePoint)
        {
            link = SymbolicLinks.KindOf(path);
            (size, modified) = TargetDetails(new FileInfo(path), isFolder, link);
        }
        else if (withDetails)
        {
            modified = ReadModified(ref item);

            // The enumeration gives the size 0, without an error, for a file it cannot read. Its time is missing then.
            size = isFolder || modified is null ? null : ReadSize(ref item);
        }

        return new FolderEntry(item.FileName.ToString(), path, isFolder, isReparsePoint, size, modified) { Link = link };
    }

    // The size and time of what a link leads to, since the link's own are those of its text. A broken link has neither. A reparse point that is not
    // a link gives its own.
    private static (long? Size, DateTime? Modified) TargetDetails(FileSystemInfo item, bool isFolder, EntryLink link)
    {
        if (link == EntryLink.Broken)
        {
            return (null, null);
        }

        FileSystemInfo target = ResolveTarget(item);
        DateTime? modified = ReadModified(target);
        return (isFolder || modified is null ? null : ReadSize(target), modified);
    }

    private static bool IsFolder(ref FileSystemEntry item)
    {
        try
        {
            return item.IsDirectory;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return false;
        }
    }

    private static bool IsReparsePoint(ref FileSystemEntry item)
    {
        try
        {
            return (item.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return true;
        }
    }

    private static long? ReadSize(ref FileSystemEntry item)
    {
        try
        {
            return item.Length;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return null;
        }
    }

    private static DateTime? ReadModified(ref FileSystemEntry item)
    {
        try
        {
            DateTime time = item.LastWriteTimeUtc.UtcDateTime;
            return time.Year == MissingItemYear ? null : time.ToLocalTime();
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return null;
        }
    }

    /// <summary>The item a link points to, to the end of the chain. The item itself when it is not a link or cannot be resolved.</summary>
    private static FileSystemInfo ResolveTarget(FileSystemInfo item)
    {
        try
        {
            return item.ResolveLinkTarget(returnFinalTarget: true) ?? item;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return item;
        }
    }

    private static long? ReadSize(FileSystemInfo item)
    {
        try
        {
            return item is FileInfo file ? file.Length : null;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return null;
        }
    }

    private static DateTime? ReadModified(FileSystemInfo item)
    {
        try
        {
            DateTime time = item.LastWriteTimeUtc;
            return time.Year == MissingItemYear ? null : time.ToLocalTime();
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The entry with its link flag and kind, size and modified time read from the file system, by its path. A search reads these only for the results it
    /// keeps, so that a large tree is not stat'ed file by file. The link flag is read here because an index does not give it, and a walk gives
    /// it already, so the flag read here is the same for a walk entry. A link has the details of its target, as <see cref="Scan"/> gives them.
    /// A detail that cannot be read is null, and the entry is returned as it was when even its path cannot be read.
    /// </summary>
    /// <param name="entry">An entry from <see cref="Scan"/> or from an index, which has no details yet.</param>
    public static FolderEntry WithDetails(FolderEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        try
        {
            FileSystemInfo item = entry.IsFolder ? new DirectoryInfo(entry.FullPath) : new FileInfo(entry.FullPath);
            bool isReparsePoint = ReadReparsePoint(item, entry.IsReparsePoint);
            EntryLink link = isReparsePoint ? SymbolicLinks.KindOf(entry.FullPath) : EntryLink.None;
            long? size;
            DateTime? modified;
            if (isReparsePoint)
            {
                (size, modified) = TargetDetails(item, entry.IsFolder, link);
            }
            else
            {
                // As Scan gives it: a folder has no size, and neither has a file whose time cannot be read.
                modified = ReadModified(item);
                size = entry.IsFolder || modified is null ? null : ReadSize(item);
            }

            return entry with { IsReparsePoint = isReparsePoint, Link = link, Size = size, Modified = modified };
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return entry with { Size = null, Modified = null };
        }
    }

    // Whether the item is a link, as the file system gives its attributes now. When they cannot be read, the flag the entry already has is kept.
    // A missing item gives the invalid attributes value, which is not a link either.
    private static bool ReadReparsePoint(FileSystemInfo item, bool known)
    {
        try
        {
            FileAttributes attributes = item.Attributes;
            return attributes != (FileAttributes)(-1) && (attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return known;
        }
    }

    private static string? FullPathOrNull(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (IsExpectedFailure(ex))
        {
            return null;
        }
    }

    private static string ErrorMessage(string folder, Exception ex)
    {
        if (File.Exists(folder))
        {
            return $"'{folder}' is a file, not a folder.";
        }

        return ex switch
        {
            DirectoryNotFoundException => $"The folder '{folder}' does not exist.",
            UnauthorizedAccessException or SecurityException => $"Access to the folder '{folder}' is denied.",
            _ => $"The folder '{folder}' cannot be read: {ex.Message}",
        };
    }
}
