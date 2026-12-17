namespace Shared.Core;

/// <summary>
/// Searches below a folder by fuzzy match (see <see cref="FuzzyMatch"/>). Each file and folder is matched by its own name, not by the folders
/// above it, so a folder can be a match itself, and the best matches are kept. A search is started with <see cref="Start"/> and run with
/// <see cref="FolderSearchRun.Run"/>, and its results can be shown while it runs (see <see cref="FolderSearchRun.Snapshot"/>).
/// </summary>
public static class FolderSearch
{
    /// <summary>The most matches a search keeps when the caller does not ask for another number.</summary>
    public const int DefaultMaxResults = 1000;

    /// <summary>
    /// Prepares a search of <paramref name="folder"/> for <paramref name="terms"/>. Nothing is read here: the folder is read when the run is run.
    /// </summary>
    /// <param name="folder">The folder to search. Its contents are searched; a link to it is followed only as the start.</param>
    /// <param name="terms">Words separated by spaces, as <see cref="FuzzyQuery.Parse"/> reads them. Blank terms match nothing.</param>
    /// <param name="options">What to keep and where to look. Null uses the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="folder"/> or <paramref name="terms"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="FolderSearchOptions.MaxResults"/> is negative.</exception>
    public static FolderSearchRun Start(string folder, string terms, FolderSearchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(terms);

        options ??= new FolderSearchOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxResults);

        return new FolderSearchRun(FullPathOrNull(folder), FuzzyQuery.Parse(terms), Normalized(options));
    }

    // The options with the excluded folders as full paths without a trailing separator, which is how the walk and the filter compare them.
    private static FolderSearchOptions Normalized(FolderSearchOptions options)
    {
        var excluded = new List<string>(options.ExcludedFolders.Count);
        foreach (string folder in options.ExcludedFolders)
        {
            ArgumentNullException.ThrowIfNull(folder);
            if (FullPathOrNull(folder) is { } full)
            {
                excluded.Add(Path.TrimEndingDirectorySeparator(full));
            }
        }

        return options with { ExcludedFolders = excluded };
    }

    private static string? FullPathOrNull(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (FolderListing.IsExpectedFailure(ex))
        {
            return null;
        }
    }
}
