using Dbx.Core;
using Dbx.Core.TransactionLogs;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The Transaction logs tab: the log of each database of a SQL Server, in a grid below a filter field, with the status row last. Marked logs are
/// truncated one at a time (Delete). The keys are in TransactionLogsView.Keys.cs, the truncation run in TransactionLogsView.Truncate.cs.
/// </summary>
/// <remarks>
/// A load runs on the view's token and its generation, and is applied only while the view is not shut down and the generation is the current one.
/// The view loads when it is made, on Alt+R and after a run; there is no timer. A failed load keeps the rows. A load keeps the marks (by name,
/// while the database can still be truncated), the statements to run and the cursor's database. The results of a run are not kept.
/// </remarks>
internal sealed partial class TransactionLogsView : BuiltInTabView
{
    private const string FilterCaption = "Filter: ";

    private readonly IApplication _app;
    private readonly ConnectionTab _connection;
    private readonly ITransactionLogLoader _loader;
    private readonly Action<string> _copy;
    private readonly Action<string> _showMessage;
    private readonly TransactionLogGridModel _model = new();
    private readonly DataGrid _grid = new();
    private readonly LogPane _pane;
    private readonly FilterField _filter;
    private readonly Label _status;

    // The token of the loads, replaced by each new load.
    private CancellationTokenSource _cancel = new();
    private int _generation;
    private bool _loading;
    private bool _shutdown;

    // The databases of the last successful load, in the order of the tab; an outcome replaces one in place, so a run does not reorder the rows.
    private List<TransactionLogInfo> _databases = [];
    private readonly HashSet<string> _marks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TransactionLogResult> _results = new(StringComparer.Ordinal);

    // The databases whose recovery model could not be set back by a run. Each stays until a load shows its model again, or is gone.
    private readonly Dictionary<string, TransactionLogRestore> _unrestored = new(StringComparer.Ordinal);

    // The results of a run that ended while the tab was not shown: shown when the tab is shown next.
    private StyledText? _pendingResults;
    private IReadOnlyList<TransactionLogRow> _rows = [];
    private DateTimeOffset? _updated;
    private string? _error;
    private string? _notice;

    /// <summary>Creates the view and starts the first load. The grid has the focus.</summary>
    /// <param name="context">The application, the connection tab, the loader and the window's copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <c>null</c>.</exception>
    public TransactionLogsView(BuiltInTabContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _app = context.App;
        _connection = context.Connection;
        _loader = context.TransactionLogs;
        _copy = context.Copy;
        _showMessage = context.ShowMessage;

        _grid.Show(_model);
        _grid.Width = Dim.Fill();
        _grid.Height = Dim.Fill();
        _pane = new LogPane(OnPaneKey) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1) };
        _pane.Add(_grid);
        _grid.Clicked += () => _pane.SetFocus();

        // A double click on the mark cell toggles it. A single click cannot: the grid's click says nothing of the cell.
        _grid.CellActivated += (row, column) =>
        {
            if (column == TransactionLogRows.MarkColumn && row < _rows.Count)
            {
                ClearNotice();
                Toggle(_rows[row]);
            }
        };
        _pane.HasFocusChanged += (_, _) => _grid.Active = _pane.HasFocus;
        _grid.Active = _pane.HasFocus;

        _filter = new FilterField(OnFilterKey) { X = FilterCaption.Length, Y = 0, Width = Dim.Fill(), Height = 1 };
        _filter.ValueChanged += (_, _) => ApplyRows();

        var caption = LiteralLabel.Literal(new Label { X = 0, Y = 0, Text = FilterCaption });
        _status = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 });
        Add(caption, _filter, _pane, _status);

        StartLoad();
    }

    /// <inheritdoc/>
    public override Hint? Hints => KeyHints.Join(
        KeyHints.Bound(Key.Space, "Space Mark"),
        KeyHints.Bound(Key.A.WithCtrl, "^A All"),
        KeyHints.Bound(Key.Delete, "Del Truncate"),
        KeyHints.Bound(Key.F5.WithShift, "⇧F5 Stop"),
        KeyHints.Bound(Key.F.WithCtrl, "^F Filter"),
        KeyHints.Bound(Key.Enter, "Enter Details"),
        KeyHints.Bound(Key.C.WithCtrl, "^C Copy"));

    /// <inheritdoc/>
    public override IReadOnlyList<PaletteCommand> PaletteCommands =>
    [
        new PaletteCommand("Mark or unmark", ToggleCursor, "Space"),
        new PaletteCommand("Mark all shown", ToggleAll, "^A"),
        new PaletteCommand("Truncate…", Truncate, "Del"),
        new PaletteCommand("Stop after this database", StopAfterCurrent, "Shift+F5"),
        new PaletteCommand("Filter", FocusFilter, "^F"),
        new PaletteCommand("Show details", ShowDetails, "Enter"),
        new PaletteCommand("Copy cell", CopyCell, "^C"),
        new PaletteCommand("Refresh", Key.R.WithAlt, "Alt+R"),
    ];

    /// <summary>The rows shown now, for the tests.</summary>
    internal IReadOnlyList<TransactionLogRow> Rows => _rows;

    /// <summary>The names of the marked databases, for the tests.</summary>
    internal IReadOnlyCollection<string> Marks => _marks;

    /// <summary>The row under the cursor, or -1 for none, for the tests.</summary>
    internal int CursorRow => _rows.Count == 0 ? -1 : _model.Position.Row;

    /// <summary>The status row's text, for the tests.</summary>
    internal string StatusLine => _status.Text;

    /// <summary>The filter field, for the tests.</summary>
    internal TextField FilterBox => _filter;

    /// <summary>The grid's pane, for the tests.</summary>
    internal View Pane => _pane;

    /// <summary>The grid, for the tests.</summary>
    internal DataGrid Grid => _grid;

    /// <summary>Loads again (Alt+R). While a run is going it does nothing but say so.</summary>
    public override void RefreshData()
    {
        if (_run is not null)
        {
            Notice("A truncation is running; the list loads again when it ends.");
            return;
        }

        StartLoad();
    }

    /// <summary>Cancels the load and the run. A late result is dropped; the core still sets the recovery model back.</summary>
    public override void Shutdown()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        _cancel.Cancel();
        _pendingResults = null;
        AbandonRun();
    }

    /// <inheritdoc/>
    protected override void OnHasFocusChanged(bool newHasFocus, View? previousFocusedView, View? focusedView)
    {
        base.OnHasFocusChanged(newHasFocus, previousFocusedView, focusedView);

        // The grid takes the focus when the window shows the tab, as in the Sessions tab.
        if (newHasFocus)
        {
            _pane.SetFocus();
            // The results of a run that ended while the tab was hidden are shown once, now that it is shown.
            if (_pendingResults is { } pending)
            {
                _pendingResults = null;
                _app.Invoke(() =>
                {
                    if (!_shutdown)
                    {
                        ShowResults(pending);
                    }
                });
            }
        }
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            (_pane.HasFocus ? (View)_filter : _pane).SetFocus();
            return true;
        }

        return base.OnKeyDown(key);
    }

    // Cancels the load in progress and starts another.
    private void StartLoad()
    {
        if (_shutdown)
        {
            return;
        }

        CancelLoad();
        int generation = _generation;
        _loading = true;
        Rebuild();
        Task<IReadOnlyList<TransactionLogInfo>> task = _loader.LoadAsync(_connection.Spec, _cancel.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => Loaded(generation, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Drops the load in progress: its result is ignored by its generation.
    private void CancelLoad()
    {
        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _generation++;
        _loading = false;
    }

    private void Loaded(int generation, Task<IReadOnlyList<TransactionLogInfo>> done)
    {
        if (_shutdown || generation != _generation || done.IsCanceled)
        {
            return;
        }

        _loading = false;
        if (done.IsFaulted)
        {
            _error = FailureMessage(done.Exception!);
            Rebuild();
            return;
        }

        string? selected = SelectedRow()?.Info.Database;
        _databases = TransactionLogRows.Sort(done.Result).ToList();
        // A database that is gone, or that has the model it had before the run again, has no statement to run any more.
        foreach (string name in _unrestored.Keys.ToList())
        {
            TransactionLogInfo? info = _databases.FirstOrDefault(other => other.Database == name);
            if (info is null || info.RecoveryModel == _unrestored[name].Before)
            {
                _unrestored.Remove(name);
            }
        }

        _marks.IntersectWith(_databases.Where(info => info.Reason is null).Select(info => info.Database));
        _updated = DateTimeOffset.Now;
        _error = null;
        ApplyRows(selected);
    }

    // Applies the filter, and keeps the cursor on its database (or its row index when that is gone).
    private void ApplyRows() => ApplyRows(SelectedRow()?.Info.Database);

    private void ApplyRows(string? selected)
    {
        int previous = _model.Position.Row;
        _rows = _databases
            .Where(info => TransactionLogRows.Matches(info.Database, _filter.Text))
            .Select(info => new TransactionLogRow(
                info,
                _marks.Contains(info.Database),
                _results.GetValueOrDefault(info.Database),
                _unrestored.GetValueOrDefault(info.Database)))
            .ToList();
        _model.Show(_rows);

        int index = _rows.ToList().FindIndex(row => row.Info.Database == selected);
        _model.Position.Row = index >= 0 ? index : Math.Clamp(previous, 0, Math.Max(0, _rows.Count - 1));
        _model.Position.FirstRow = Math.Clamp(_model.Position.FirstRow, 0, Math.Max(0, _rows.Count - 1));
        Rebuild();
    }

    private TransactionLogRow? SelectedRow()
    {
        int row = _model.Position.Row;
        return row >= 0 && row < _rows.Count ? _rows[row] : null;
    }

    private void Rebuild()
    {
        _status.Text = TransactionLogRows.StatusText(new TransactionLogStatus(
            Marked: _marks.Count,
            Hidden: _marks.Count - _rows.Count(row => row.Marked),
            TotalBytes: _databases.Sum(info => info.TotalBytes ?? 0),
            Databases: _databases.Count,
            Updated: _updated,
            Loading: _loading,
            Progress: _run is { } run ? $"truncating {run.Current.Database} ({run.Next} of {run.Targets.Count})" : null,
            Notice: _notice,
            Error: _error));
        _grid.Redraw();
    }

    private void Notice(string text)
    {
        _notice = text;
        Rebuild();
    }

    private void ClearNotice()
    {
        if (_notice is not null)
        {
            _notice = null;
            Rebuild();
        }
    }

    private static string FailureMessage(AggregateException exception)
    {
        Exception error = exception.InnerException ?? exception;
        return error is DbxException failure ? failure.Message : $"unexpected error: {error.GetType().Name}";
    }

    // The filter field, whose keys go to the view first (see OnFilterKey).
    private sealed class FilterField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }

    // The grid's pane: it takes the focus, and the keys go to the function first (see OnPaneKey).
    private sealed class LogPane : View
    {
        private readonly Func<Key, bool> _onKey;

        public LogPane(Func<Key, bool> onKey)
        {
            _onKey = onKey;
            CanFocus = true;
        }

        protected override bool OnKeyDown(Key key) => _onKey(key) || base.OnKeyDown(key);
    }
}
