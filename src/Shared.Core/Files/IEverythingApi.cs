namespace Shared.Core;

/// <summary>
/// The calls of Everything's SDK that a search needs, in managed types. The real one (see <see cref="EverythingApi"/>) talks to the Everything
/// program over the SDK's IPC; a test gives a fake. A call is made whole: a search sets up, queries and reads its results in one call, because
/// the SDK keeps its settings for the whole process, so another search could otherwise change them in between.
/// </summary>
internal interface IEverythingApi
{
    /// <summary>
    /// Runs <paramref name="search"/> against Everything's index, matching against full paths, and gives the total number of matches and up to
    /// <paramref name="maxResults"/> of them.
    /// </summary>
    /// <exception cref="EverythingException">Everything did not answer, such as when it is not running.</exception>
    EverythingSearchResult Search(string search, int maxResults);
}

/// <summary>
/// One match of an Everything search: its full path, and its file attributes as the file system gives them (a null <see cref="Attributes"/>
/// when Everything could not give them). A folder has the directory attribute, and a link has the reparse-point attribute, as a walk sees them.
/// </summary>
internal readonly record struct EverythingItem(string FullPath, uint? Attributes)
{
    // FILE_ATTRIBUTE_DIRECTORY and FILE_ATTRIBUTE_REPARSE_POINT.
    private const uint DirectoryAttribute = 0x10;
    private const uint ReparsePointAttribute = 0x400;

    /// <summary>Whether the item is a folder. An item without attributes is a file, as the walk would show a file it could not classify.</summary>
    public bool IsFolder => Attributes is { } attributes && (attributes & DirectoryAttribute) != 0;

    /// <summary>Whether the item is a link. An item without attributes is not treated as one, so that a walk never has to guess.</summary>
    public bool IsReparsePoint => Attributes is { } attributes && (attributes & ReparsePointAttribute) != 0;
}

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
