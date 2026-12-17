namespace Shared.Core;

/// <summary>
/// Chooses where a search takes its candidates from. On Windows, that is Everything's index (see <see cref="EverythingSource"/>) when the SDK
/// can be reached, and the folder walk otherwise. Elsewhere it is always the walk, as Everything is a Windows program.
/// </summary>
/// <remarks>
/// The choice is made per search, and it is made for each folder when the search runs: a folder that the index does not cover is walked, and
/// the source reports which it used (see <see cref="EverythingSource.SourceNote"/>).
/// </remarks>
public static class CandidateSources
{
    /// <summary>
    /// When false, <see cref="ForSearch"/> always walks, even on Windows. This is for tests, so that their results do not depend on the
    /// Everything index of the machine they run on.
    /// </summary>
    internal static bool UseIndex { get; set; } = true;

    /// <summary>The source for one search. Each search takes its own, since an index source keeps what its search did.</summary>
    public static IFileCandidateSource ForSearch()
    {
        if (UseIndex && OperatingSystem.IsWindows())
        {
            return Choose(EverythingApi.TryCreate());
        }

        return FolderWalk.Default;
    }

    /// <summary>The source that asks <paramref name="api"/> for the candidates, or walks the folder when there is no API.</summary>
    internal static IFileCandidateSource Choose(IEverythingApi? api) =>
        api is null ? FolderWalk.Default : new EverythingSource(api, FolderWalk.Default);
}
