using System.Runtime.Versioning;

namespace Shared.Core;

/// <summary>
/// Everything's SDK through <see cref="EverythingNative"/>. A search sets the SDK's settings, queries, and reads the results, one search at a
/// time, since the settings are shared by the whole process.
/// </summary>
/// <remarks>
/// A query that does not answer is reported with the SDK's error code (see <see cref="EverythingException"/>). Anything else the SDK does
/// wrong, such as a DLL that is missing or of the wrong kind, is thrown as it is, and <see cref="EverythingSource"/> treats every failure the
/// same way: it walks the folder instead. A cancelled search is the exception: it is not a failure, and it is thrown as an
/// <see cref="OperationCanceledException"/>.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class EverythingApi : IEverythingApi
{
    // The one field a candidate needs (EVERYTHING_REQUEST_FULL_PATH_AND_FILE_NAME in the SDK header). Only the full path is
    // requested: asking for the attributes makes Everything read each result from the disk, which costs far more than the query itself. The folder
    // flag comes from the index instead (see EverythingNative.IsFolderResult).
    private const uint RequestFullPathAndFileName = 0x00000004;

    // Results are checked for cancellation this often while they are read.
    private const uint CancellationInterval = 256;

    // The SDK keeps its settings and results for the whole process, so one query at a time. A query in progress cannot be stopped, but a search
    // that has been superseded must not wait for it, nor run its own query: it is cancelled while it waits, before its query is set up.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private EverythingApi()
    {
    }

    /// <summary>The API for this process, or null when the process is not on Windows or has no SDK DLL for its architecture.</summary>
    public static EverythingApi? TryCreate() => OperatingSystem.IsWindows() && EverythingNative.FileName() is not null ? new EverythingApi() : null;

    /// <inheritdoc />
    public EverythingSearchResult Search(string search, int maxResults, CancellationToken cancellation)
    {
        Gate.Wait(cancellation);
        try
        {
            cancellation.ThrowIfCancellationRequested();

            EverythingNative.SetSearchW(search);
            // Match the names only, as the search matches them. A folder term with a backslash still restricts the results to the folder.
            EverythingNative.SetMatchPath(0);
            EverythingNative.SetMax((uint)maxResults);
            EverythingNative.SetRequestFlags(RequestFullPathAndFileName);
            if (EverythingNative.QueryW(1) == 0)
            {
                throw new EverythingException(EverythingNative.GetLastError());
            }

            uint count = EverythingNative.GetNumResults();
            var items = new EverythingItem[count];
            for (uint i = 0; i < count; i++)
            {
                if (i % CancellationInterval == 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                }

                items[i] = new EverythingItem(FullPath(i), EverythingNative.IsFolderResult(i) != 0);
            }

            return new EverythingSearchResult(EverythingNative.GetTotResults(), items);
        }
        finally
        {
            Gate.Release();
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
