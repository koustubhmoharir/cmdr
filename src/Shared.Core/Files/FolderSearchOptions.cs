namespace Shared.Core;

/// <summary>
/// What a <see cref="FolderSearch"/> keeps and where it looks. Every property has a default, so the empty options are a plain search of the whole
/// folder that keeps <see cref="FolderSearch.DefaultMaxResults"/> matches.
/// </summary>
public sealed record FolderSearchOptions
{
    /// <summary>The most matches the search keeps, the best by score. More matches may exist; the snapshot says so. Zero keeps none.</summary>
    public int MaxResults { get; init; } = FolderSearch.DefaultMaxResults;

    /// <summary>
    /// The full paths of the folders whose contents are not searched. The folder itself is still a candidate, as an entry of its parent, but
    /// nothing below it is.
    /// </summary>
    public IReadOnlyList<string> ExcludedFolders { get; init; } = [];

    /// <summary>
    /// Decides which matches are counted and kept. Null keeps every match. It is not asked about candidates that do not match. It is given the
    /// entry without its size and modified time, which are read only for the results that are kept.
    /// </summary>
    public Func<FolderEntry, bool>? Filter { get; init; }

    /// <summary>Where the candidates come from. Null walks the folder tree (see <see cref="FolderWalk"/>).</summary>
    public IFileCandidateSource? Source { get; init; }

    /// <summary>
    /// Reads the details of a result the search keeps: its link flag, size and modified time. Null reads them from the file system. A source whose
    /// entries already have their details, such as an archive's, gives them as they are, with the identity.
    /// </summary>
    public Func<FolderEntry, FolderEntry>? ReadDetails { get; init; }
}
