namespace Shared.Core;

/// <summary>
/// The default candidate source: every entry below a folder, found by walking the tree depth first, and an entry comes before its descendants.
/// It does not follow links, so a link cycle cannot loop, and it skips folders that cannot be read. An excluded folder is listed, as an entry of
/// its parent, but the walk does not enter it. Nothing is matched here; the search scores each entry the walk gives.
/// </summary>
public sealed class FolderWalk : IFileCandidateSource
{
    /// <summary>The shared walk. It keeps no state between searches, so one instance serves them all.</summary>
    public static FolderWalk Default { get; } = new();

    /// <summary>
    /// Gives the entries below <paramref name="folder"/> as the caller enumerates them. Nothing is read until then.
    /// </summary>
    /// <exception cref="ArgumentNullException">A parameter is <c>null</c>.</exception>
    public IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(excludedFolders);

        return Walk(folder, excludedFolders, cancellation);
    }

    private static IEnumerable<FolderEntry> Walk(string folder, IReadOnlyList<string> excludedFolders, CancellationToken cancellation)
    {
        // An explicit stack of open folders, so that a deep tree cannot overflow the call stack.
        var open = new Stack<IEnumerator<FolderListing.ScannedEntry>>();
        try
        {
            IEnumerator<FolderListing.ScannedEntry>? start = OpenFolder(folder);
            if (start is null)
            {
                yield break;
            }

            open.Push(start);
            while (open.Count > 0)
            {
                cancellation.ThrowIfCancellationRequested();

                IEnumerator<FolderListing.ScannedEntry> current = open.Peek();
                bool more;
                try
                {
                    more = current.MoveNext();
                }
                catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
                {
                    more = false; // a folder that fails part way ends there; the rest of the walk goes on
                }

                if (!more)
                {
                    open.Pop().Dispose();
                    continue;
                }

                FolderEntry entry = current.Current.Entry;
                yield return entry;

                if (entry.IsFolder && !entry.IsReparsePoint && !ExcludedFolders.IsExcluded(entry.FullPath, excludedFolders))
                {
                    IEnumerator<FolderListing.ScannedEntry>? child = OpenFolder(entry.FullPath);
                    if (child is not null)
                    {
                        open.Push(child);
                    }
                }
            }
        }
        finally
        {
            while (open.Count > 0)
            {
                open.Pop().Dispose();
            }
        }
    }

    /// <summary>The enumeration of a folder, or null when the folder cannot be opened.</summary>
    private static IEnumerator<FolderListing.ScannedEntry>? OpenFolder(string path)
    {
        try
        {
            // No details are read here. A candidate needs only its name, its path and whether it is a folder, which the enumeration gives. The
            // search reads the details of the results it keeps (see FolderListing.WithDetails).
            return FolderListing.Scan(Path.GetFullPath(path), (_, _) => false).GetEnumerator();
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }
}

/// <summary>Tells whether a path lies in one of the folders that a search does not enter.</summary>
internal static class ExcludedFolders
{
    /// <summary>Whether the path is one of the excluded folders, or is below one.</summary>
    public static bool IsExcluded(string path, IReadOnlyList<string> excluded)
    {
        foreach (string folder in excluded)
        {
            if (PathComparison.Comparer.Equals(path, folder) || IsBelow(path, folder))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the path is below one of the excluded folders. The excluded folder itself is not below itself.</summary>
    public static bool IsBelow(string path, IReadOnlyList<string> excluded)
    {
        foreach (string folder in excluded)
        {
            if (IsBelow(path, folder))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsBelow(string path, string folder)
    {
        if (folder.Length == 0 || path.Length <= folder.Length || !path.StartsWith(folder, Comparison))
        {
            return false;
        }

        // A folder that ends in a separator (a root) is the start of every path below it, and any other is followed by one.
        return folder[^1] == Path.DirectorySeparatorChar || path[folder.Length] == Path.DirectorySeparatorChar;
    }

    private static StringComparison Comparison =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
