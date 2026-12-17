using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// Everything's SDK through <see cref="EverythingNative"/>. A search sets the SDK's settings, queries, and reads the results, all under one lock,
/// since the settings are shared by the whole process.
/// </summary>
/// <remarks>
/// A query that does not answer is reported with the SDK's error code (see <see cref="EverythingException"/>). Anything else the SDK does
/// wrong, such as a DLL that is missing or of the wrong kind, is thrown as it is, and <see cref="EverythingSource"/> treats every failure the
/// same way: it walks the folder instead.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class EverythingApi : IEverythingApi
{
    // The fields a candidate needs (see EVERYTHING_REQUEST_FILE_NAME, _PATH, _FULL_PATH_AND_FILE_NAME and _ATTRIBUTES in the SDK header). The
    // attributes say whether a result is a folder and whether it is a link, so that no candidate is looked up on disk.
    private const uint RequestFileName = 0x00000001;
    private const uint RequestPath = 0x00000002;
    private const uint RequestFullPathAndFileName = 0x00000004;
    private const uint RequestAttributes = 0x00000100;

    // What Everything_GetResultAttributes gives for a result whose attributes it cannot give (INVALID_FILE_ATTRIBUTES).
    private const uint InvalidAttributes = 0xFFFFFFFF;

    private static readonly Lock Gate = new();

    private EverythingApi()
    {
    }

    /// <summary>The API for this process, or null when the process is not on Windows or has no SDK DLL for its architecture.</summary>
    public static EverythingApi? TryCreate() => OperatingSystem.IsWindows() && EverythingNative.FileName() is not null ? new EverythingApi() : null;

    /// <inheritdoc />
    public EverythingSearchResult Search(string search, int maxResults)
    {
        lock (Gate)
        {
            EverythingNative.SetSearchW(search);
            // Match the names only, as the search matches them. A folder term with a backslash still restricts the results to the folder.
            EverythingNative.SetMatchPath(0);
            EverythingNative.SetMax((uint)maxResults);
            EverythingNative.SetRequestFlags(RequestFileName | RequestPath | RequestFullPathAndFileName | RequestAttributes);
            if (EverythingNative.QueryW(1) == 0)
            {
                throw new EverythingException(EverythingNative.GetLastError());
            }

            uint count = EverythingNative.GetNumResults();
            var items = new EverythingItem[count];
            for (uint i = 0; i < count; i++)
            {
                uint attributes = EverythingNative.GetResultAttributes(i);
                items[i] = new EverythingItem(FullPath(i), attributes == InvalidAttributes ? null : attributes);
            }

            return new EverythingSearchResult(EverythingNative.GetTotResults(), items);
        }
    }

    // The full path of a result. The length is asked for first, so that the buffer is the size it needs; the SDK's count is not relied on
    // beyond the terminating null, which is found in the buffer.
    private static unsafe string FullPath(uint index)
    {
        uint length = EverythingNative.GetResultFullPathNameW(index, null, 0);
        var buffer = new char[length + 1];
        uint written;
        fixed (char* start = buffer)
        {
            written = EverythingNative.GetResultFullPathNameW(index, start, (uint)buffer.Length);
        }

        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end >= 0 ? end : (int)Math.Min(written, buffer.Length));
    }
}
