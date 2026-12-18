namespace Shared.Core;

/// <summary>One match of a <see cref="FolderSearch"/>: the entry, its path below the folder, its score and where the match is in that path.</summary>
/// <param name="Entry">The entry that matched.</param>
/// <param name="RelativePath">The entry's path below the searched folder, with <c>/</c> as the separator. Only its last part, the entry's name, was matched.</param>
/// <param name="Score">The fuzzy score (see <see cref="FuzzyMatch"/>). A higher score ranks first.</param>
/// <param name="Positions">The indexes in <paramref name="RelativePath"/> of the characters that matched, sorted, for highlighting.</param>
public sealed record FolderSearchResult(FolderEntry Entry, string RelativePath, int Score, IReadOnlyList<int> Positions);

/// <summary>
/// The state of a <see cref="FolderSearchRun"/> at one moment: the best matches so far, best first, and how far the search has got.
/// </summary>
/// <param name="Results">The matches the search keeps, sorted by score, the best first. Ties are ordered as <see cref="FolderSearchRun"/> ranks
/// them: a file before a folder, then the folder of the relative path part by part, then the shorter name. Each entry has its size and modified time read, since only the kept results are read.</param>
/// <param name="Candidates">How many entries the source has given so far, matching or not.</param>
/// <param name="Matched">How many entries have matched so far, including the ones the search no longer keeps.</param>
/// <param name="Truncated">Whether more matches exist than the search keeps (<paramref name="Matched"/> is more than the most it keeps).</param>
/// <param name="Finished">Whether the walk has covered the whole source. Only then are the results the final ones.</param>
public sealed record FolderSearchSnapshot(
    IReadOnlyList<FolderSearchResult> Results,
    long Candidates,
    long Matched,
    bool Truncated,
    bool Finished);
