namespace Shared.Core;

/// <summary>
/// The content search of a folder tree: the text of every file below a folder is matched with the editors' <see cref="SearchPattern"/>, and
/// the matching lines are kept per file. A search is started with <see cref="Start"/> and run with <see cref="ContentSearchRun.Run"/>, and its
/// results can be shown while it runs (see <see cref="ContentSearchRun.Snapshot"/>).
/// </summary>
/// <remarks>
/// The walk follows the rules of <see cref="ContentWalkIo"/>: it never follows a link, never enters or searches a <c>.git</c> entry, honours
/// the git ignore files unless the query includes ignored files, and applies the include and exclude globs. The matching is the same as the
/// editors', so a line the search finds is a line the find bar highlights.
/// </remarks>
public static class ContentSearch
{
    /// <summary>The most matching lines a search keeps when the options do not ask for another number.</summary>
    public const int DefaultMaxLines = 10_000;

    /// <summary>
    /// Prepares a search of <paramref name="folder"/> for <paramref name="query"/>. Nothing is read from the tree here: the folder is read when
    /// the run is run, and its git ignore files are read then too.
    /// </summary>
    /// <param name="folder">The folder to search. A link to it is followed, as the name search does.</param>
    /// <param name="query">What to look for, and the globs and the ignored toggle of the find row.</param>
    /// <param name="options">What to keep and where to look. Null uses the defaults.</param>
    /// <param name="error">Null when a run is returned. "invalid pattern" when a regex does not compile. Null with no run when the text is empty.</param>
    /// <returns>The run, or null when there is no search to run (see <paramref name="error"/>).</returns>
    /// <exception cref="ArgumentNullException">A parameter, or a glob text in the query, is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The options hold a negative <see cref="ContentSearchOptions.MaxLines"/>, a
    /// <see cref="ContentSearchOptions.Threads"/> below 1, or a buffer size below 4.</exception>
    public static ContentSearchRun? Start(string folder, ContentQuery query, ContentSearchOptions? options, out string? error)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(query.Include);
        ArgumentNullException.ThrowIfNull(query.Exclude);

        options ??= new ContentSearchOptions();
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxLines);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Threads, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.BufferSize, 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxLineUnits, 1);

        SearchPattern? pattern = SearchPattern.Create(query.Pattern, out error);
        if (pattern is null)
        {
            return null;
        }

        return new ContentSearchRun(
            FullPathOrNull(folder),
            pattern,
            ContentPrefilter.Create(query.Pattern),
            GlobList.Parse(query.Include),
            GlobList.Parse(query.Exclude),
            Normalized(options.ExcludedFolders),
            query.IncludeIgnored,
            options);
    }

    // The excluded folders as full paths without a trailing separator, which is how the walk compares them.
    private static IReadOnlyList<string> Normalized(IReadOnlyList<string> folders)
    {
        var excluded = new List<string>(folders.Count);
        foreach (string folder in folders)
        {
            ArgumentNullException.ThrowIfNull(folder);
            if (FullPathOrNull(folder) is { } full)
            {
                excluded.Add(Path.TrimEndingDirectorySeparator(full));
            }
        }

        return excluded;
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
