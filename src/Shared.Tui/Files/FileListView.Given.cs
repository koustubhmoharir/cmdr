namespace Shared.Tui.Files;

/// <summary>
/// The Given mode of the find session of <see cref="FileListView"/>: rows the owner gives, such as the recent files (<see cref="FindMode.Given"/>). The
/// list draws them with its columns and details, and moves over them with its tree keys, but it searches nothing and filters nothing: the owner gives
/// the rows again to change them. Opening a folder, or a search, ends the session.
/// </summary>
public sealed partial class FileListView
{
    /// <summary>
    /// Shows rows the owner gives, in the Given mode. The first call outside a Given session begins one, as a search begins one: the folder shown is
    /// remembered, the marks are cleared, and the directory rows collapsed are <paramref name="collapsed"/>. A later call in the session replaces the
    /// rows and keeps the collapsed rows of the session, so <paramref name="collapsed"/> is ignored there. The cursor stays on
    /// <paramref name="keepPath"/> when that row is shown, else goes to <paramref name="fallbackRow"/>, clamped. Does nothing when no folder is shown.
    /// </summary>
    /// <param name="rows">The rows, in the order they are shown, depth first (see <see cref="GivenRow"/>).</param>
    /// <param name="keepPath">The full path of the row the cursor stays on when it is shown, or null.</param>
    /// <param name="fallbackRow">The row the cursor goes to when the row at <paramref name="keepPath"/> is not shown.</param>
    /// <param name="collapsed">The full paths of the directory rows collapsed when the session begins. Null collapses none.</param>
    /// <param name="expandAll">
    /// True to show every directory row expanded. The rows collapsed are not forgotten, and while this is set Left and Right do not collapse and
    /// expand a row. Each call sets it again, so the owner shows the rows as they were when it is false.
    /// </param>
    public void ShowGiven(IReadOnlyList<GivenRow> rows, string? keepPath, int fallbackRow, IEnumerable<string>? collapsed = null, bool expandAll = false)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (_disposed || Folder.Length == 0)
        {
            return;
        }

        // A load still pending, also one that EndGiven started to end this session, would end the session these rows are shown in once it applied, so
        // it is cancelled, and the session goes on.
        CancelLoad();
        if (!IsGiven)
        {
            CancelSearchWorker();
            BeginFindSession(given: true);
            if (collapsed is not null)
            {
                _collapsed.UnionWith(collapsed);
            }

            // A Given session starts with no marks, and no search's run or results: it shows only the rows given.
            _marks.Clear();
            _run = null;
            _searchRun = null;
            IsSearching = true;
            SetSearchMode(FindMode.Given);
            SearchTerms = string.Empty;
            ContentQuery = null;
            ContentStatus = null;
            _contentFiles = [];
            ContentFileCount = 0;
            MatchCount = 0;
            IsSearchTruncated = false;
            Error = null;
            _searchKeepsCursor = false;
            ResetNameWidth();
        }

        _expandAll = expandAll;
        PutRows([.. rows.Select(RowOf)], keepPath, fallbackRow);
        Notify();
    }

    /// <summary>
    /// Ends the Given session. The folder shows again, with the selection it had when the session began, as a find ends. Does nothing outside a
    /// Given session.
    /// </summary>
    public void EndGiven()
    {
        if (_disposed || !IsGiven)
        {
            return;
        }

        EndSearch();
    }

    /// <summary>
    /// The full paths of the directory rows collapsed in the find session: those a Given session began with, and those collapsed since. They are
    /// kept until the next find session begins, so the owner can keep them after the session ends.
    /// </summary>
    public IReadOnlyCollection<string> CollapsedRows => _collapsed.ToArray();

    /// <summary>
    /// The text shown in place of the rows when a Given session has none, such as <c>No recent files.</c>. Null shows the usual <c>No matches.</c>
    /// The owner sets it with the rows, since it may depend on them.
    /// </summary>
    public string? GivenEmptyText { get; set; }

    // The row shown for a row the owner gives: a find's row, with its bullet and its faint flag.
    private static FindRow RowOf(GivenRow row) =>
        new(row.Entry, row.Depth, row.IsDirectory, row.Directory, row.Name, row.Matched, Pinned: row.Pinned, Faint: row.Faint);
}
