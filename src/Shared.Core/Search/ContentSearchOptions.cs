namespace Shared.Core;

/// <summary>
/// What a content search looks for: the text with its case, whole word and regex toggles, the include and exclude globs of the find row
/// (comma-separated, in <c>.gitignore</c> syntax), and whether ignored files are included.
/// </summary>
/// <param name="Pattern">The text and its toggles, as the editors' find bar has them.</param>
/// <param name="Include">The globs of the files to include, or empty for every file.</param>
/// <param name="Exclude">The globs of the files and folders to leave out, or empty for none.</param>
/// <param name="IncludeIgnored">True to search the files that git ignores, too.</param>
public sealed record ContentQuery(SearchQuery Pattern, string Include = "", string Exclude = "", bool IncludeIgnored = false);

/// <summary>
/// What a <see cref="ContentSearch"/> keeps and where it looks. Every property has a default, so the empty options are a search of the
/// whole folder that keeps <see cref="ContentSearch.DefaultMaxLines"/> lines, on one thread per core, with the real git environment.
/// </summary>
public sealed record ContentSearchOptions
{
    /// <summary>The most matching lines the search keeps. Once that many are kept and one more matches, the search stops and says so.</summary>
    public int MaxLines { get; init; } = ContentSearch.DefaultMaxLines;

    /// <summary>
    /// The full paths of the folders whose contents are not searched. A folder in this list is not entered, and neither is anything below it.
    /// </summary>
    public IReadOnlyList<string> ExcludedFolders { get; init; } = [];

    /// <summary>The number of worker threads that walk and search at once. At least 1.</summary>
    public int Threads { get; init; } = Environment.ProcessorCount;

    /// <summary>The home and XDG folders that git's global ignore files are read from. Null for the real environment; a test passes its own.</summary>
    public GitEnvironment? Git { get; init; }

    /// <summary>The chunk size of a file read, in bytes. At least 4.</summary>
    internal int BufferSize { get; init; } = ContentFileSearch.DefaultBufferSize;

    /// <summary>Uses the managed file system APIs even on Linux. Tests use it to check that the two paths agree.</summary>
    internal bool ManagedIo { get; init; }

    /// <summary>The longest line that is searched, in units. A file with a longer line stops there. Tests use a small one.</summary>
    internal int MaxLineUnits { get; init; } = ContentFileSearch.DefaultMaxLineUnits;

    /// <summary>Reads the details of a file the search keeps. Null reads them from the file system. Tests set it to count the reads.</summary>
    internal Func<FolderEntry, FolderEntry>? ReadDetails { get; init; }

    /// <summary>Called on a worker thread with the relative path of each file, before the file is opened. Tests use it to hold a worker.</summary>
    internal Action<string>? BeforeFile { get; init; }
}
