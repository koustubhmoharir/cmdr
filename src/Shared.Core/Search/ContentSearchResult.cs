namespace Shared.Core;

/// <summary>One file that has matching lines: its entry, its path relative to the searched folder, and those lines in file order.</summary>
/// <param name="Entry">The file. Its size and modified time are read for the files a snapshot keeps.</param>
/// <param name="RelativePath">The path relative to the searched folder, with <c>/</c> between names.</param>
/// <param name="Lines">The matching lines, in file order.</param>
public sealed record ContentFileMatch(FolderEntry Entry, string RelativePath, IReadOnlyList<ContentLine> Lines);

/// <summary>
/// What a search has found so far, taken by <see cref="ContentSearchRun.Snapshot"/>. The counts are those of the search up to now, and
/// <see cref="Finished"/> says whether the search has ended.
/// </summary>
/// <param name="Files">The files with matching lines, ordered by their relative path, name by name: names compare without case, then in ordinal order.</param>
/// <param name="FilesSearched">The regular files that were read and searched, binary files included.</param>
/// <param name="BinaryFiles">The files that were skipped as binary.</param>
/// <param name="LongLineFiles">The files whose search ended at a line longer than the limit.</param>
/// <param name="MatchedLines">The matching lines kept, which is at most the limit on lines.</param>
/// <param name="Truncated">True when the limit on lines was reached and more matching lines existed.</param>
/// <param name="TimedOut">True when the regex timed out. The results are then incomplete, and the search stopped.</param>
/// <param name="Finished">True when the search has ended, whether it covered everything or stopped at the limit or a timeout.</param>
public sealed record ContentSearchSnapshot(
    IReadOnlyList<ContentFileMatch> Files,
    long FilesSearched,
    long BinaryFiles,
    long LongLineFiles,
    long MatchedLines,
    bool Truncated,
    bool TimedOut,
    bool Finished);
