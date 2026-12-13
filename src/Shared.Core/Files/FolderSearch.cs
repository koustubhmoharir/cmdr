namespace Shared.Core;

/// <summary>
/// Finds entries below a folder by name. The search walks the tree depth first, and an entry comes before its descendants. It does
/// not follow links, so a link cycle cannot loop, and it skips folders that cannot be read.
/// </summary>
public static class FolderSearch
{
    /// <summary>The most results a search returns when the caller does not ask for another limit.</summary>
    public const int DefaultMaxResults = 10000;

    /// <summary>
    /// The entries below <paramref name="folder"/> that match <paramref name="terms"/>. The search is lazy, so results can be shown
    /// while it runs. Nothing is read until the sequence is enumerated.
    /// </summary>
    /// <param name="folder">The folder to search. It may be a link, but links inside it are not followed.</param>
    /// <param name="terms">Words separated by spaces. An entry matches when at least one word is in its name and every word is in
    /// its full path, ignoring case. Without words nothing matches.</param>
    /// <param name="filter">Decides which matches are returned. It does not stop the walk into folders.</param>
    /// <param name="maxResults">The search stops after this many results.</param>
    /// <param name="cancellation">Checked before each entry, so that a search with no matches can still be stopped.</param>
    /// <exception cref="ArgumentNullException"><paramref name="folder"/> or <paramref name="terms"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxResults"/> is negative.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested while the sequence is enumerated.</exception>
    public static IEnumerable<FolderEntry> Find(
        string folder,
        string terms,
        Func<FolderEntry, bool>? filter = null,
        int maxResults = DefaultMaxResults,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentOutOfRangeException.ThrowIfNegative(maxResults);

        string[] words = terms.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Scan(folder, words, filter, maxResults, cancellation);
    }

    private static IEnumerable<FolderEntry> Scan(
        string folder,
        string[] words,
        Func<FolderEntry, bool>? filter,
        int maxResults,
        CancellationToken cancellation)
    {
        if (words.Length == 0 || maxResults == 0)
        {
            yield break;
        }

        // An explicit stack of open folders, so that a deep tree cannot overflow the call stack.
        var open = new Stack<IEnumerator<FolderListing.ScannedEntry>>();
        try
        {
            IEnumerator<FolderListing.ScannedEntry>? start = OpenFolder(folder, words);
            if (start is null)
            {
                yield break;
            }

            open.Push(start);
            int found = 0;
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
                    more = false; // a folder that fails part way ends there; the rest of the search goes on
                }

                if (!more)
                {
                    open.Pop().Dispose();
                    continue;
                }

                (FolderEntry entry, bool isMatch) = current.Current;
                if (isMatch && (filter is null || filter(entry)))
                {
                    yield return entry;
                    if (++found >= maxResults)
                    {
                        yield break;
                    }
                }

                if (entry.IsFolder && !entry.IsReparsePoint)
                {
                    IEnumerator<FolderListing.ScannedEntry>? child = OpenFolder(entry.FullPath, words);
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

    private static bool IsMatch(ReadOnlySpan<char> name, string fullPath, string[] words)
    {
        bool nameMatches = false;
        foreach (string word in words)
        {
            if (!fullPath.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            nameMatches |= name.Contains(word, StringComparison.OrdinalIgnoreCase);
        }

        return nameMatches;
    }

    /// <summary>The enumeration of a folder, or null when the folder cannot be opened.</summary>
    private static IEnumerator<FolderListing.ScannedEntry>? OpenFolder(string path, string[] words)
    {
        try
        {
            return FolderListing.Scan(Path.GetFullPath(path), (name, fullPath) => IsMatch(name, fullPath, words)).GetEnumerator();
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }
}
