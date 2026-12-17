namespace Shared.Core;

/// <summary>
/// The calls of Everything's SDK that a search needs, in managed types. The real one (see <see cref="EverythingApi"/>) talks to the Everything
/// program over the SDK's IPC; a test gives a fake. A call is made whole: a search sets up, queries and reads its results in one call, because
/// the SDK keeps its settings for the whole process, so another search could otherwise change them in between.
/// </summary>
internal interface IEverythingApi
{
    /// <summary>
    /// Runs <paramref name="search"/> against Everything's index, matching against names, and gives the total number of matches and up to
    /// <paramref name="maxResults"/> of them. A search that is cancelled before its query starts is not run; a query that has started runs to
    /// its end, since the SDK cannot stop one.
    /// </summary>
    /// <exception cref="EverythingException">Everything did not answer, such as when it is not running.</exception>
    /// <exception cref="OperationCanceledException">The search was cancelled before it ran.</exception>
    EverythingSearchResult Search(string search, int maxResults, CancellationToken cancellation);
}

/// <summary>
/// One match of an Everything search: its full path, and whether it is a folder, as Everything's index has it. The index does not say whether a
/// match is a link, so <see cref="IsFolder"/> is all the search gets from it; the link flag is read from the disk for the results it keeps.
/// </summary>
internal readonly record struct EverythingItem(string FullPath, bool IsFolder);

/// <summary>The answer to an Everything search: how many matched in all, and the first of them that were asked for.</summary>
internal sealed record EverythingSearchResult(long Total, IReadOnlyList<EverythingItem> Items);

/// <summary>Everything refused to answer a search, with the SDK's error code (such as 2 when Everything is not running).</summary>
internal sealed class EverythingException : Exception
{
    public EverythingException(uint errorCode)
        : base($"Everything did not answer the search (SDK error {errorCode}).")
    {
        ErrorCode = errorCode;
    }

    /// <summary>The SDK's error code, as Everything_GetLastError gives it.</summary>
    public uint ErrorCode { get; }
}
