namespace Shared.Core;

/// <summary>
/// Supplies the entries that a <see cref="FolderSearch"/> scores. The default source walks the folder tree (see <see cref="FolderWalk"/>). A source
/// that has an index may return only the entries that are likely to match, which makes the search quicker, because the search does not walk
/// the tree.
/// </summary>
/// <remarks>
/// A source may return more entries than match. The search scores every entry it is given with <see cref="FuzzyMatch"/>, so an entry that the
/// source returns but that does not match is dropped, and a source never has to be exact. A source must not return an entry that it has not
/// checked exists, and it must not return entries below an excluded folder, though the search drops those too.
/// </remarks>
public interface IFileCandidateSource
{
    /// <summary>
    /// The entries below <paramref name="folder"/> that may match <paramref name="query"/>. The entries are read as the caller enumerates them,
    /// so that a search can publish its results while the source goes on.
    /// </summary>
    /// <param name="folder">The full path of the searched folder. Entries are given with their full paths, below it.</param>
    /// <param name="query">The parsed search. A source that can prefilter by it may use it, and a source that cannot may ignore it.</param>
    /// <param name="excludedFolders">The full paths of the folders whose contents are not searched. A walk does not enter them.</param>
    /// <param name="cancellation">Checked as the entries are read, so that a search can be stopped.</param>
    IEnumerable<FolderEntry> Candidates(string folder, FuzzyQuery query, IReadOnlyList<string> excludedFolders, CancellationToken cancellation);
}
