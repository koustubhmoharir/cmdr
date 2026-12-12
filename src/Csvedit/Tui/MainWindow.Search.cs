using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Core;
using Shared.Tui.Grid;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Csvedit.Tui;

/// <summary>
/// The search of the window, on the search bar of the shared grid search (<see cref="GridSearchController"/>, as dbx has it): Ctrl+F opens the bar,
/// F3 and Shift+F3 move through the matches, Esc cancels a running search and then closes the bar, and Alt+N counts the matching rows.
/// </summary>
/// <remarks>
/// <para>
/// <b>Background.</b> A search reads a snapshot of the document taken on the UI thread (<see cref="CsvDocument.Snapshot"/>), so the file's rows
/// are read on the thread pool. Its result is applied on the UI thread only while the document has the version it started on; an edit meanwhile
/// drops it. The snapshot holds the rows the index has read so far.
/// </para>
/// <para>
/// <b>Count.</b> The count runs the bar's pattern over the scope in the background. A document change during it discards the count.
/// </para>
/// </remarks>
internal sealed partial class MainWindow : IGridSearchHost
{
    /// <summary>Ctrl+F: opens the search bar, with its field focused.</summary>
    internal static readonly Key FindKey = Key.F.WithCtrl;

    /// <summary>F3: the next match. Shift+F3: the previous one.</summary>
    internal static readonly Key FindNextKey = Key.F3;

    /// <summary>Shift+F3: the previous match.</summary>
    internal static readonly Key FindPreviousKey = Key.F3.WithShift;

    /// <summary>Alt+N: counts the rows that match the bar's pattern, in the background.</summary>
    internal static readonly Key CountKey = Key.N.WithAlt;

    /// <summary>The message while the rows are counted.</summary>
    internal const string Counting = "Counting…";

    /// <summary>The message of a count that was cancelled.</summary>
    internal const string CountCancelled = "Count cancelled";

    /// <summary>The message of a search that is typed nothing (Alt+N with an empty bar).</summary>
    internal const string TypeASearch = "Type a search first (Ctrl+F).";

    /// <summary>The message when a search or replace scope contains only formulas.</summary>
    private const string FindFileColumnsOnly = "Find covers file columns only";

    // The count running, or null. Its completion applies only while it is the running one.
    private CancellationTokenSource? _counting;

    private (long Version, ColumnMap? Map) _searchModel;
    private long _searchVersion;

    /// <summary>The search and count keys. Returns false for a key they do not bind (Esc, when nothing is searched, is the window's).</summary>
    private bool HandleSearchKey(Key key)
    {
        if (key == Key.Esc)
        {
            if (_counting is not null)
            {
                CancelCount(message: true);
                return true;
            }

            if (_search.IsSearching)
            {
                _search.CancelSearch();
                return true;
            }

            if (_search.IsOpen)
            {
                _search.Close();
                return true;
            }

            return false;
        }

        if (key == FindKey)
        {
            _search.Open(focusBar: true);
            return true;
        }

        if (key == FindNextKey || key == FindPreviousKey)
        {
            _search.Find(next: key == FindNextKey);
            return true;
        }

        if (key == CountKey)
        {
            CountMatchingRows();
            return true;
        }

        return false;
    }

    // The search's finder: the matches after (or before) the cursor, in a snapshot of the document taken now (on the UI thread, where the search starts).
    private Task<(GridCell? Cell, bool Wrapped)> FindMatchAsync(
        SearchPattern pattern,
        IReadOnlyList<int> columns,
        GridCell cursor,
        bool next,
        CancellationToken cancellation)
    {
        ColumnMap map = _model.Map;
        IReadOnlyList<int> fileColumns = map.FileColumns(columns);
        if (fileColumns.Count == 0)
        {
            return Task.FromException<(GridCell?, bool)>(new InvalidOperationException(FindFileColumnsOnly));
        }

        // The search excludes its starting column. The formula area follows the last file column.
        int fileColumn = map.FileColumn(cursor.Column) ?? map.FileColumnCount - (next ? 1 : 0);
        DocumentSnapshot snapshot = _document.Snapshot();
        return FindInSnapshotAsync(snapshot, map, pattern, fileColumns, cursor.Row, fileColumn, next, cancellation);
    }

    private static async Task<(GridCell? Cell, bool Wrapped)> FindInSnapshotAsync(
        DocumentSnapshot snapshot,
        ColumnMap map,
        SearchPattern pattern,
        IReadOnlyList<int> fileColumns,
        int row,
        int fileColumn,
        bool next,
        CancellationToken cancellation)
    {
        // The completion is not on the UI thread: the controller runs it there through the window's invoke, so the wait must not capture it.
        SearchHit? hit = await DocumentSearch.FindAsync(snapshot, pattern, fileColumns, row, fileColumn, next, cancellation).ConfigureAwait(false);
        return hit is null ? (null, false) : (new GridCell(hit.Row, map.ViewOfFile(hit.Column)), hit.Wrapped);
    }

    /// <summary>
    /// Alt+N: opens the bar when it is closed (with its last query), then counts the rows that match its pattern over the scope, in the background.
    /// The count's message is the number of rows; a count that is still running is replaced by a new one.
    /// </summary>
    internal void CountMatchingRows()
    {
        if (!_search.IsOpen)
        {
            _search.Open(focusBar: false);
        }

        CancelCount(message: false);
        IReadOnlyList<int> columns = _model.Map.FileColumns(_model.Selection.SearchColumns);
        if (columns.Count == 0)
        {
            ShowMessage(FindFileColumnsOnly, error: true);
            return;
        }

        if (_search.Pattern is not { } pattern)
        {
            ShowMessage(_search.Bar.Query.Text.Length == 0 ? TypeASearch : GridSearchController.InvalidPattern, error: true);
            return;
        }

        DocumentSnapshot snapshot = _document.Snapshot();
        long version = SearchVersion;
        var counting = new CancellationTokenSource();
        _counting = counting;
        ShowMessage(Counting, error: false);
        Task<long> task = DocumentSearch.CountRowsAsync(snapshot, pattern, columns, counting.Token);
        task.ContinueWith(
            finished => _invoke(() => FinishCount(counting, version, finished)),
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    /// <summary>Applies the count only while its request and search model are current.</summary>
    private void FinishCount(CancellationTokenSource counting, long version, Task<long> finished)
    {
        if (_disposed || !ReferenceEquals(_counting, counting))
        {
            return;
        }

        _counting = null;
        if (finished.IsCanceled || version != SearchVersion)
        {
            return;
        }

        if (finished.IsFaulted)
        {
            Exception? error = finished.Exception?.InnerException;
            if (error is TimeoutException)
            {
                ShowMessage(GridSearchController.TimedOut, error: true);
            }
            else if (error is not (IOException or ObjectDisposedException))
            {
                ShowMessage(error?.Message ?? "The count failed.", error: true);
            }

            return;
        }

        long rows = finished.Result;
        ShowMessage(rows == 1 ? "1 row matches" : $"{rows:N0} rows match", error: false);
    }

    // Cancels the running count, if any. Its completion is then not the running one, and is dropped.
    private void CancelCount(bool message)
    {
        if (_counting is not { } counting)
        {
            return;
        }

        _counting = null;
        counting.Cancel();
        if (message)
        {
            ShowMessage(CountCancelled, error: false);
        }
    }

    /// <inheritdoc/>
    void IGridSearchHost.ShowSearchBar(bool open)
    {
        // The bar takes the row above the hints, and the message line moves up one row for it. A count belongs to the bar's pattern, so it ends with it.
        _search.Bar.Visible = open;
        _grid.Height = Dim.Fill(open ? 3 : 2);
        _message.Y = Pos.AnchorEnd(open ? 3 : 2);
        if (!open)
        {
            CancelCount(message: false);
        }

        SetNeedsLayout();
        RefreshBars();
    }

    /// <inheritdoc/>
    void IGridSearchHost.FocusGrid() => _grid.SetFocus();

    /// <inheritdoc/>
    void IGridSearchHost.ShowMessage(string text)
    {
        if (text.Length == 0)
        {
            ClearMessage();
            return;
        }

        ShowMessage(text, error: false);
    }

    /// <inheritdoc/>
    IGridModel? IGridSearchHost.ShownModel => _model;

    /// <inheritdoc/>
    void IGridSearchHost.SetHighlights(Func<int, int, bool>? match) =>
        _grid.SetHighlight(match is null ? null : (row, column) =>
            _model.Map.FileColumn(column) is { } file && match(row, _model.Map.ViewOfFile(file)));

    /// <inheritdoc/>
    void IGridSearchHost.RedrawGrid()
    {
        _grid.Redraw();
        RefreshBars();
    }

    /// <inheritdoc/>
    long IGridSearchHost.ModelVersion => SearchVersion;

    /// <summary>Identifies the document version and view map used to launch a search.</summary>
    private long SearchVersion
    {
        get
        {
            var current = (_document.Version, _model.Map);
            if (_searchModel != current)
            {
                _searchModel = current;
                _searchVersion++;
            }

            return _searchVersion;
        }
    }
}
