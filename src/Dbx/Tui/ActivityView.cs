using System.Globalization;
using Dbx.Core;
using Dbx.Core.Activity;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The Sessions tab: the sessions of the connection's server (<see cref="ActivityLoader"/>), in the order of <see cref="ActivityOrder"/>, in a
/// grid. Row 0 holds the database box and the search field; the grid fills the rows below, and the status row is the last one.
/// </summary>
/// <remarks>
/// <para>
/// A load runs on the view's token and its generation (<see cref="_generation"/>, which Alt+R and a stop's refresh move on). A result is applied
/// on the UI thread only while the view is not shut down and its generation is the current one; a cancelled load is silent. The view loads when
/// it is made, then every <see cref="RefreshInterval"/> while it is shown and not paused; a tick while a load runs is skipped. A failed load keeps
/// the rows of the last successful one and shows its error until the next successful load.
/// </para>
/// <para>
/// The cursor is kept on its session across a load: the session id under the cursor is found in the new rows; when it is gone, the cursor keeps
/// its row index. The note after each session id is computed at each successful load, from the window's query tabs
/// (<see cref="BuiltInTabContext.FindSessionTab"/>).
/// </para>
/// <para>
/// A stop (<see cref="IActivityLoader.CancelQueryAsync"/>, <see cref="IActivityLoader.KillSessionAsync"/>) runs on its own token, so that a refresh
/// does not cancel it; the view refreshes at once after it. Its outcome is the notice, which the next key clears. Shutdown cancels the loads and the
/// stops and removes the timer, so a late result finds nothing to change.
/// </para>
/// </remarks>
internal sealed partial class ActivityView : BuiltInTabView
{
    /// <summary>How often the view loads while it is shown and not paused.</summary>
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(5);

    // The layout of row 0: the caption and the box, then the caption and the search field.
    private const int DatabaseLabelWidth = 10;
    private const int BoxWidth = 24;
    private const int SearchLabelX = DatabaseLabelWidth + BoxWidth + 2;
    private const string DatabaseCaption = "Database: ";
    private const string SearchCaption = "Search query: ";
    private const int SearchLabelWidth = 14; // The length of SearchCaption.

    private readonly IApplication _app;
    private readonly ConnectionTab _connection;
    private readonly IActivityLoader _loader;
    private readonly Action<string> _copy;
    private readonly Func<int, TabOwner?> _findSessionTab;
    private readonly Action<TabOwner> _goToTab;
    private readonly ActivityGridModel _model = new();
    private readonly DataGrid _grid = new();
    private readonly ActivityPane _pane;
    private readonly SearchField _search;
    private readonly Label _status;

    // The database box is replaced when the databases change (its labels are fixed), with its drop-down popup, which Attach adds to this view.
    // Both are set by AddDatabaseBox, which the constructor calls first.
    private ChoiceBox _database = null!;
    private PickerOutsideClick? _databaseOutsideClick;
    private View? _databasePopup;
    private List<string> _databaseNames = [];
    private string? _chosenDatabase;

    // The logical columns the grid shows (see ActivityRows.Columns): the database column is left out while a database is chosen. Set with the layout.
    private IReadOnlyList<int> _columns = ActivityRows.Columns(showDatabase: true);

    // The token of the loads: Alt+R and a stop's refresh replace it, cancelling the loads of the old one. Shutdown cancels it.
    private CancellationTokenSource _cancel = new();

    // The token of the stops: only Shutdown cancels it, so that a refresh does not drop a stop's outcome.
    private readonly CancellationTokenSource _stopping = new();

    // The generation of the loads: a result of an earlier generation is dropped.
    private int _generation;
    private bool _loading;
    private bool _paused;
    private bool _shutdown;
    private object? _timer;

    // The last successful load, and the state the status row shows.
    private ActivitySnapshot? _snapshot;
    private DateTimeOffset? _updated;
    private IReadOnlyDictionary<int, string> _tabs = new Dictionary<int, string>();
    private IReadOnlyList<ActivityRow> _rows = [];
    private string? _error;
    private string? _notice;

    /// <summary>Creates the view, starts the first load and the refresh timer. The grid has the focus.</summary>
    /// <param name="context">The application, the connection tab, the activity loader and the window's copy, owner lookup and go-to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <c>null</c>.</exception>
    public ActivityView(BuiltInTabContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _app = context.App;
        _connection = context.Connection;
        _loader = context.Activity;
        _copy = context.Copy;
        _findSessionTab = context.FindSessionTab;
        _goToTab = context.GoToTab;

        _grid.Show(_model);
        _grid.X = 0;
        _grid.Y = 0;
        _grid.Width = Dim.Fill();
        _grid.Height = Dim.Fill();
        _pane = new ActivityPane(OnPaneKey) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1) };
        _pane.Add(_grid);
        _grid.Clicked += () => _pane.SetFocus();

        // The grid's cursor is drawn as the focus only while its pane has it (see DataGrid.Active).
        _pane.HasFocusChanged += (_, _) => _grid.Active = _pane.HasFocus;
        _grid.Active = _pane.HasFocus;

        _search = new SearchField(OnSearchKey) { X = SearchLabelX + SearchLabelWidth, Y = 0, Width = Dim.Fill(), Height = 1 };
        _search.ValueChanged += (_, _) => ApplyRows();

        // Literal: the status texts have underscores (pg_read_all_stats), which a label would read as hotkey markers.
        var databaseCaption = LiteralLabel.Literal(new Label { X = 0, Y = 0, Text = DatabaseCaption });
        var searchCaption = LiteralLabel.Literal(new Label { X = SearchLabelX, Y = 0, Text = SearchCaption });
        _status = LiteralLabel.Literal(new Label { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 });
        Add(databaseCaption, searchCaption, _search, _pane, _status);

        // The box is added last, so that its drop-down is drawn over the other subviews.
        AddDatabaseBox([ActivityRows.AllDatabases], 0);

        _timer = _app.AddTimeout(RefreshInterval, Tick);
        StartLoad();
    }

    /// <inheritdoc/>
    public override Hint? Hints => KeyHints.Join(
        KeyHints.Bound(Key.C.WithCtrl, "^C Stop"),
        KeyHints.Bound(Key.Y.WithCtrl, "^Y Copy"),
        KeyHints.Bound(Key.G.WithCtrl, "^G Go to tab"),
        KeyHints.Bound(Key.P.WithAlt, "Alt+P Pause"));

    /// <inheritdoc/>
    public override IReadOnlyList<PaletteCommand> PaletteCommands =>
    [
        new PaletteCommand("Stop session…", Key.C.WithCtrl, "^C"),
        new PaletteCommand("Copy…", Key.Y.WithCtrl, "^Y"),
        new PaletteCommand("Go to tab", Key.G.WithCtrl, "^G"),
        new PaletteCommand("Show query", Key.Enter, "Enter"),
        new PaletteCommand(_paused ? "Resume refresh" : "Pause refresh", Key.P.WithAlt, "Alt+P"),
        new PaletteCommand("Refresh", Key.R.WithAlt, "Alt+R"),
    ];

    /// <summary>The rows shown now, after the filters and in the order of the view, for the tests.</summary>
    internal IReadOnlyList<ActivityRow> Rows => _rows;

    /// <summary>The row under the cursor, or -1 for none, for the tests.</summary>
    internal int CursorRow => _rows.Count == 0 ? -1 : _model.Position.Row;

    /// <summary>The logical columns the grid shows now (see <see cref="ActivityRows.Columns"/>), for the tests.</summary>
    internal IReadOnlyList<int> Columns => _columns;

    /// <summary>The grid's cursor column, zero-based, for the tests.</summary>
    internal int CursorGridColumn => _model.Position.Column;

    /// <summary>The status row's text, for the tests and the drawing.</summary>
    internal string StatusLine => _status.Text;

    /// <summary>The search field, for the tests.</summary>
    internal TextField SearchBox => _search;

    /// <summary>The database box, for the tests.</summary>
    internal ChoiceBox DatabaseBox => _database;

    /// <summary>The grid, for the tests.</summary>
    internal DataGrid Grid => _grid;

    /// <summary>The grid's pane, which has the focus when the grid does, for the tests.</summary>
    internal View Pane => _pane;

    /// <summary>Whether the automatic refresh is paused.</summary>
    internal bool Paused => _paused;

    /// <summary>Loads the sessions again now (Alt+R). The load in progress is cancelled.</summary>
    public override void RefreshData() => RefreshNow();

    /// <summary>Cancels the loads and the stops, removes the timer. A late result is dropped.</summary>
    public override void Shutdown()
    {
        if (_shutdown)
        {
            return;
        }

        _shutdown = true;
        _cancel.Cancel();
        _stopping.Cancel();
        if (_timer is { } timer)
        {
            _app.RemoveTimeout(timer);
            _timer = null;
        }
    }

    /// <summary>
    /// The automatic refresh: loads when the view is shown, not paused and no load runs. Returns true to keep the timer; false once the view is shut
    /// down. Called by the timer; the tests call it directly.
    /// </summary>
    internal bool Tick()
    {
        if (_shutdown)
        {
            return false;
        }

        if (Visible && !_paused && !_loading)
        {
            StartLoad();
        }

        return true;
    }

    /// <inheritdoc/>
    protected override void OnHasFocusChanged(bool newHasFocus, View? previousFocusedView, View? focusedView)
    {
        base.OnHasFocusChanged(newHasFocus, previousFocusedView, focusedView);

        // The window gives the view the focus when it shows the tab, and Terminal.Gui may give it to the first child on the way (the search field, or
        // the box). The grid takes the focus instead, so that its keys work at once, as they do after a tab is opened.
        if (newHasFocus)
        {
            _pane.SetFocus();
        }
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        // Tab and Shift+Tab go round the box, the search field and the grid, in that order.
        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            CycleFocus(forward: key == Key.Tab);
            return true;
        }

        if (key == Key.P.WithAlt)
        {
            TogglePause();
            return true;
        }

        return base.OnKeyDown(key);
    }

    // Starts a load of the connection's sessions: the rows wait for it, the status says it runs.
    private void StartLoad()
    {
        int generation = _generation;
        _loading = true;
        Rebuild();
        Task<ActivitySnapshot> task = _loader.LoadAsync(_connection.Spec, _cancel.Token);
        _ = task.ContinueWith(
            done => _app.Invoke(() => Loaded(generation, done)),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    // Cancels the loads in progress and starts a new one: the results of the cancelled ones are dropped by their generation.
    private void RefreshNow()
    {
        if (_shutdown)
        {
            return;
        }

        _cancel.Cancel();
        _cancel = new CancellationTokenSource();
        _generation++;
        StartLoad();
    }

    // A load's result, on the UI thread. A failed load keeps the rows and shows the error; a successful one replaces the rows, computes the tab
    // labels and keeps the cursor on its session.
    private void Loaded(int generation, Task<ActivitySnapshot> done)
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

        ActivitySnapshot snapshot = done.Result;
        _snapshot = snapshot;
        _updated = DateTimeOffset.Now;
        _error = null;
        _tabs = TabLabels(snapshot.Sessions);
        ApplyRows();
    }

    // The note of the query tab that owns each session, by session id: [#N] for a tab of this connection, [connection #N] for a tab of another
    // connection tab of the window, where N is the tab's number in its connection's tab bar (built-in tabs count). Read on the UI thread at each load.
    private IReadOnlyDictionary<int, string> TabLabels(IReadOnlyList<SessionActivity> sessions)
    {
        var labels = new Dictionary<int, string>();
        foreach (SessionActivity session in sessions)
        {
            if (_findSessionTab(session.SessionId) is not { } owner)
            {
                continue;
            }

            int index = owner.Connection.Tabs.ToList().IndexOf(owner.Tab);
            if (index < 0)
            {
                continue;
            }

            string number = (index + 1).ToString(CultureInfo.InvariantCulture);
            labels[session.SessionId] = ReferenceEquals(owner.Connection, _connection)
                ? "[#" + number + "]"
                : "[" + owner.Connection.Title + " #" + number + "]";
        }

        return labels;
    }

    // Applies the loaded sessions, the database and the search to the rows, and keeps the cursor on its session (or its row index when the
    // session is gone). The database box follows the databases the sessions are in. The grid's columns follow the chosen database; the cursor
    // stays on its logical column (see PositionOf).
    private void ApplyRows()
    {
        int? selected = SelectedRow()?.Session.SessionId;
        int previous = _model.Position.Row;
        int logicalColumn = CursorColumn();
        IReadOnlyList<SessionActivity> sessions = _snapshot?.Sessions ?? [];
        UpdateDatabases(sessions);

        IReadOnlyList<SessionActivity> shown = ActivityFilter.Apply(sessions, _chosenDatabase, _search.Text);
        _rows = ActivityOrder.Sort(shown)
            .Select(session => new ActivityRow(session, _tabs.TryGetValue(session.SessionId, out string? tab) ? tab : string.Empty))
            .ToList();
        _columns = ActivityRows.Columns(showDatabase: _chosenDatabase is null);
        _model.Show(_rows, _columns);

        int index = selected is { } id ? IndexOfSession(id) : -1;
        _model.Position.Row = index >= 0 ? index : Math.Clamp(previous, 0, Math.Max(0, _rows.Count - 1));
        _model.Position.FirstRow = Math.Clamp(_model.Position.FirstRow, 0, Math.Max(0, _rows.Count - 1));
        _model.Position.Column = PositionOf(_columns, logicalColumn);
        _model.Position.FirstColumn = Math.Clamp(_model.Position.FirstColumn, 0, Math.Max(0, _columns.Count - 1));
        Rebuild();
    }

    // The logical column under the cursor, read through the columns the grid shows now.
    private int CursorColumn() => _columns[Math.Clamp(_model.Position.Column, 0, _columns.Count - 1)];

    // The grid's column of a logical column after the columns change: the same column when it is still shown; else the first shown column after
    // it, which takes its place (the database column hidden gives the user column); else the last shown column.
    private static int PositionOf(IReadOnlyList<int> columns, int logical)
    {
        for (int index = 0; index < columns.Count; index++)
        {
            if (columns[index] >= logical)
            {
                return index;
            }
        }

        return columns.Count - 1;
    }

    private int IndexOfSession(int id)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i].Session.SessionId == id)
            {
                return i;
            }
        }

        return -1;
    }

    // The row under the cursor, or null when none is shown.
    private ActivityRow? SelectedRow()
    {
        int row = _model.Position.Row;
        return row >= 0 && row < _rows.Count ? _rows[row] : null;
    }

    // The databases of the sessions: the box is replaced when the list changes, keeping the chosen database when it is still listed, else All.
    private void UpdateDatabases(IReadOnlyList<SessionActivity> sessions)
    {
        List<string> names = ActivityFilter.Databases(sessions).ToList();
        if (names.SequenceEqual(_databaseNames, StringComparer.Ordinal))
        {
            return;
        }

        _databaseNames = names;
        string? kept = names.FirstOrDefault(name => string.Equals(name, _chosenDatabase, StringComparison.OrdinalIgnoreCase));
        _chosenDatabase = kept;
        // Adding a view can move the focus to it (Terminal.Gui gives the focus to a new focusable subview when the view has it), so the part that had
        // the focus is given it again after the box is replaced.
        int part = FocusedPart();
        RemoveDatabaseBox();
        AddDatabaseBox([ActivityRows.AllDatabases, .. names], kept is null ? 0 : names.IndexOf(kept) + 1);
        FocusPart(part);
    }

    // The part of the view that has the focus: 0 the box, 1 the search field, 2 the grid; -1 for none.
    private int FocusedPart() => _database.HasFocus ? 0 : _search.HasFocus ? 1 : _pane.HasFocus ? 2 : -1;

    // Gives the focus to a part (see FocusedPart); the grid for none.
    private void FocusPart(int part)
    {
        View target = part switch
        {
            0 => _database,
            1 => _search,
            _ => _pane,
        };
        target.SetFocus();
    }

    // Adds the box with the labels and the shown index, then attaches its drop-down. Attach adds the popup to this view as its last subview, so
    // the popup is the one subview that is new after it.
    private void AddDatabaseBox(IReadOnlyList<string> labels, int index)
    {
        var box = new ChoiceBox(labels, index) { X = DatabaseLabelWidth, Y = 0, Width = BoxWidth };
        box.Changed += OnDatabaseChanged;
        Add(box);
        List<View> before = SubViews.ToList();
        box.Attach(this);
        _database = box;
        _databaseOutsideClick = new PickerOutsideClick(_app, this, box, box.Picker!);
        _databasePopup = SubViews.FirstOrDefault(view => !before.Contains(view));
    }

    // Removes the box and its popup from this view and disposes them. Called only once the box exists (see AddDatabaseBox).
    private void RemoveDatabaseBox()
    {
        _databaseOutsideClick?.Dispose();
        _database.Changed -= OnDatabaseChanged;
        Remove(_database);
        _database.Dispose();
        if (_databasePopup is { } popup)
        {
            Remove(popup);
            popup.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _databaseOutsideClick?.Dispose();
        base.Dispose(disposing);
    }

    // A database picked in the box: All (index 0) keeps every database.
    private void OnDatabaseChanged()
    {
        _chosenDatabase = _database.Index == 0 ? null : _database.Label;
        ApplyRows();
    }

    // Tab moves the focus round the box, the search field and the grid.
    private void CycleFocus(bool forward)
    {
        View[] order = [_database, _search, _pane];
        int current = _database.HasFocus ? 0 : _search.HasFocus ? 1 : 2;
        int next = (current + (forward ? 1 : order.Length - 1)) % order.Length;
        order[next].SetFocus();
    }

    // Alt+P: the automatic refresh pauses, or resumes.
    private void TogglePause()
    {
        _paused = !_paused;
        Rebuild();
    }

    // Puts the status row in step with the state, and draws the grid again.
    private void Rebuild()
    {
        _status.Text = ActivityRows.StatusText(new ActivityStatus(
            Shown: _rows.Count,
            Total: _snapshot?.Sessions.Count ?? 0,
            Updated: _updated,
            Loading: _loading,
            Paused: _paused,
            Visibility: _snapshot?.Visibility,
            Notice: _notice,
            Error: _error));
        _grid.Redraw();
    }

    // Clears the notice: a key does it, as the window's message is cleared by the next key.
    private void ClearNotice()
    {
        if (_notice is not null)
        {
            _notice = null;
            Rebuild();
        }
    }

    // The message of a failed load or stop: a DbxException's message, or the type of any other exception, as the other tabs say.
    private static string FailureMessage(AggregateException exception)
    {
        Exception error = exception.InnerException ?? exception;
        return error is DbxException failure ? failure.Message : $"unexpected error: {error.GetType().Name}";
    }

    // The search field: Down moves to the grid, Esc clears the text; the printable keys are typed, as the field does.
    private bool OnSearchKey(Key key)
    {
        ClearNotice();
        if (key == Key.CursorDown)
        {
            _pane.SetFocus();
            return true;
        }

        if (key == Key.Esc && _search.Text.Length > 0)
        {
            _search.Text = string.Empty;
            return true;
        }

        return false;
    }

    // The grid's pane: Up from its top row goes to the search field (Down from the field comes back, see OnSearchKey). Its other keys are the grid's
    // (see ActivityView.Keys.cs); a printable key starts a search; the rest goes on to the view.
    private bool OnPaneKey(Key key)
    {
        ClearNotice();
        if (key == Key.CursorUp && (_rows.Count == 0 || _model.Position.Row == 0))
        {
            _search.SetFocus();
            return true;
        }

        if (OnGridKey(key))
        {
            return true;
        }

        if (!key.IsCtrl && !key.IsAlt && key.TryGetPrintableRune(out _))
        {
            // The character goes to the end of the search text, and the caret follows it, so that the next keys type after it.
            _search.SetFocus();
            _search.Text += key.AsRune.ToString();
            _search.InvokeCommand(Command.RightEnd);
            return true;
        }

        if (_grid.HandleKey(key))
        {
            _grid.Redraw();
            return true;
        }

        return false;
    }

    // The field of the search, whose keys go to the view first (see OnSearchKey).
    private sealed class SearchField(Func<Key, bool> onKey) : TextField
    {
        protected override bool OnKeyDown(Key key) => onKey(key) || base.OnKeyDown(key);
    }

    // The grid's pane: it takes the focus, and the keys go to the function first (see OnPaneKey).
    private sealed class ActivityPane : View
    {
        private readonly Func<Key, bool> _onKey;

        public ActivityPane(Func<Key, bool> onKey)
        {
            _onKey = onKey;
            CanFocus = true;
        }

        protected override bool OnKeyDown(Key key) => _onKey(key) || base.OnKeyDown(key);
    }
}
