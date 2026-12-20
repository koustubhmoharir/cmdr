namespace Cleanup.Core.Scan;

/// <summary>A copy of the progress of a scan at one moment.</summary>
/// <param name="CategoriesFinished">The categories that have finished.</param>
/// <param name="ItemsSeen">The candidates looked at so far.</param>
/// <param name="BytesFound">The bytes of the items that may go so far.</param>
public sealed record CleanupProgressSnapshot(int CategoriesFinished, long ItemsSeen, long BytesFound);

/// <summary>
/// The progress of a scan, for a screen to poll. Every member is safe to call from any thread: the scan runs its categories in parallel. The
/// <see cref="CategoryFinished"/> event is raised on the thread of the category that finished, so a screen must marshal it to its own thread.
/// </summary>
public sealed class CleanupProgress
{
    private readonly object _lock = new();
    private int _categoriesFinished;
    private long _itemsSeen;
    private long _bytesFound;

    /// <summary>Raised when a category has finished, with its result as the category found it (before the items listed in more than one category are dropped).</summary>
    public event Action<CategoryResult>? CategoryFinished;

    public event Action<IReadOnlyList<(string Id, string Title)>>? CategoriesReady;
    public event Action<string, long>? CategoryProgress;

    internal void Ready(IReadOnlyList<(string Id, string Title)> categories) => CategoriesReady?.Invoke(categories);
    internal void Advance(string id, long count) => CategoryProgress?.Invoke(id, count);

    /// <summary>The progress at this moment.</summary>
    public CleanupProgressSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new CleanupProgressSnapshot(_categoriesFinished, _itemsSeen, _bytesFound);
        }
    }

    internal void ItemSeen()
    {
        lock (_lock)
        {
            _itemsSeen++;
        }
    }

    internal void ItemAccepted(long bytes)
    {
        lock (_lock)
        {
            _bytesFound += bytes;
        }
    }

    internal void CategoryDone(CategoryResult result)
    {
        lock (_lock)
        {
            _categoriesFinished++;
        }

        CategoryFinished?.Invoke(result);
    }
}
