using System.IO;
using Cfgedit.Core;
using Cfgedit.Tui;
using Logvu.Core.Config;
using Logvu.Core.Detail;
using Logvu.Core.Filter;
using Logvu.Core.Parsing;
using Logvu.Core.Store;
using Logvu.Core.Timeline;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Logvu.Tui;

/// <summary>
/// Connects the store to the timeline and the event detail. It owns the store subscription and the <see cref="TimelineModel"/>, applies
/// the store's updates on the UI thread, opens and closes the detail, and keeps the message line and the hints current.
/// </summary>
/// <remarks>
/// <para>
/// <b>Threads.</b> The store raises its updates on its worker thread, the model's loads complete on the thread pool, and a detail read
/// completes on the thread pool. All of them post their work to the UI thread. Everything else runs on the UI thread.
/// </para>
/// <para>
/// <b>Start.</b> The timeline starts with the first update that is the initial run or a resync (a failed first run is followed by a
/// resync). Until then the view shows "Loading…".
/// </para>
/// <para>
/// <b>Detail.</b> Enter, Right or <c>l</c> opens the selected event: the model pauses, the detail replaces the timeline in the window, and
/// its read starts. Esc, Left or <c>h</c> closes it: the read is cancelled, the timeline comes back as it was, and the model is not touched.
/// Store updates go on reaching the model while the detail is open. A read that completes after the detail was closed is ignored.
/// </para>
/// <para>
/// <b>Edit.</b> F4 edits the config in cfgedit, in the tab in place of the timeline. When the editor reports a save, the config is loaded
/// again: a load that fails shows its error and keeps the timeline; one that loads is kept in <see cref="SwitchTo"/> with the active filter
/// (<see cref="SwitchFilter"/>), and the controller is done, so the host shows the set again with that config.
/// </para>
/// </remarks>
internal sealed class TimelineController : IDisposable, ISearchHost
{
    /// <summary>
    /// The active filter carried from one set to the next, as F4 switches to a reloaded config with it. A null <see cref="Filter"/> carries
    /// "every event", which differs from no carried filter: a set started without one takes the filter its config's minimum level gives.
    /// </summary>
    internal readonly record struct CarriedFilter(EventFilter? Filter);

    /// <summary>The text of the key hints with no selection in the timeline. The data is <see cref="LogvuHints.Timeline"/>.</summary>
    internal static string Hints => LogvuHints.Timeline.Text;

    /// <summary>The text of the key hints while the timeline's selected row has a selection, which <c>c</c> copies.</summary>
    internal static string SelectionHints => LogvuHints.TimelineSelection.Text;

    /// <summary>The text of the key hints while the detail is open and has no selection.</summary>
    internal static string DetailHints => LogvuHints.Detail.Text;

    /// <summary>The text of the key hints while the detail is open and has a selection, which <c>c</c> copies.</summary>
    internal static string DetailSelectionHints => LogvuHints.DetailSelection.Text;

    /// <summary>How long a new retention gap stays in the status. The gap stays in the store's status.</summary>
    internal static readonly TimeSpan GapShownFor = TimeSpan.FromSeconds(10);

    /// <summary>How long a notice of a filter key or a copy stays on the message line.</summary>
    internal static readonly TimeSpan NoticeShownFor = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long a reload may hold the page on screen before the page is drawn faint. A reload that settles sooner shows the page as it
    /// was, with no change in its look; one that takes longer shows that it is still loading.
    /// </summary>
    internal static readonly TimeSpan HeldDimAfter = TimeSpan.FromMilliseconds(300);

    private readonly IApplication _app;
    private readonly LogStore? _store;
    private readonly bool _journal;
    internal Action? LoadOlder { get; set; }
    private readonly IDetailSource _details;
    private readonly LogvuConfig _config;
    private readonly Action<Action> _post;
    private readonly TimelineModel _model;
    private readonly TimelineView _view;
    private readonly MessageLine _message;
    private readonly HintsLine _hintsLine;
    private readonly SearchController _search;
    private readonly Action<EventFilter?, Action<FilterEdit?>> _editFilter;

    // The host of the tab that shows the controller: Ctrl+Q quits it, and Ctrl+O browses its files. The done callback is called after a reload
    // by F4, and may be null.
    private readonly IEditorHost _host;
    private readonly Action? _done;

    // F4 (see EditConfig): the editor, or null when the controller has none (only tests make such a controller), the reload of the config after a
    // save, and the error dialog. The check is kept by the controller, so that it lives as long as the window.
    private readonly Action<string, TabConfigEditorOptions, Action<bool>>? _editFile;
    private readonly Action<string, Action<(LogvuConfig? Value, string? Error)>> _reload;
    private readonly Action<string, string> _showError;
    private readonly LogvuConfigCheck _check = new();
    private StoreStatus? _storeStatus;
    private RetentionGap? _latestGap;
    private bool _gapShown;
    private int _gapEpoch;
    private bool _started;
    private DetailSession? _detail;
    private EventFilter? _filter;
    private Notice? _notice;
    private int _noticeEpoch;
    private int _armedHold;
    private string _statusText = "Loading…";
    private string _statusHints = string.Empty;

    // What the message line shows as last set, so that a row is only changed, and drawn, when its text changes.
    private string? _shownLeft;
    private string? _shownRight;
    private Notice? _shownNotice;
    private volatile bool _disposed;

    /// <summary>Creates the controller and the window. Call <see cref="Start"/> to subscribe to the store and start it.</summary>
    /// <param name="app">The initialized application.</param>
    /// <param name="store">The store to show. It must not be started yet.</param>
    /// <param name="details">Reads the details of the events. The store's by default; a test may hold or fail the reads.</param>
    /// <param name="config">The configuration of the set.</param>
    /// <param name="host">
    /// The host of the tab that shows the controller. Ctrl+Q quits the host and Ctrl+O browses its files. The store starts paused, so the
    /// controller reads nothing until <see cref="Activate"/>.
    /// </param>
    /// <param name="post">
    /// Runs a continuation on the UI thread. The application's <see cref="IApplication.Invoke(Action)"/> by default.
    /// </param>
    /// <param name="source">The rows the timeline loads and searches. The store's by default; a test may supply its own.</param>
    /// <param name="compare">Orders the keys of <paramref name="source"/>. The store's order by default.</param>
    /// <param name="editFilter">
    /// Shows the filter editor over the active filter, and calls its callback with the edit, or <c>null</c> when it was cancelled. The editor is
    /// shown in the timeline's tab with <see cref="FilterDialog.Ask(IApplication, View?, EventFilter?, TimeZoneInfo, Action{FilterEdit?})"/> by default.
    /// </param>
    /// <param name="initialFilter">
    /// The filter the timeline starts with, when a set is shown again after F4 reloaded its config. Without one the filter is the config's
    /// minimum level.
    /// </param>
    /// <param name="editFile">
    /// Shows the editor for the config file in the tab (F4) and calls its closed callback when it has gone. Null means F4 does nothing.
    /// </param>
    /// <param name="reload">
    /// Loads the config file again after the editor saved it, and calls its callback with the config, or the error to show (both null for a
    /// cancelled load). The config's load in the tab by default (<see cref="LogvuHost.LoadConfig"/>).
    /// </param>
    /// <param name="showError">Shows an error (title, message) for the editor or the reload, in the timeline's tab. An error dialog by default.</param>
    /// <param name="done">
    /// Called when the controller is done after F4 reloaded the config (see <see cref="SwitchTo"/>), so the host shows the set again. Nothing is
    /// called when it is <c>null</c>.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument other than <paramref name="post"/>, <paramref name="source"/>, <paramref name="compare"/>, <paramref name="editFilter"/>, <paramref name="initialFilter"/>, <paramref name="editFile"/>, <paramref name="reload"/>, <paramref name="showError"/> and <paramref name="done"/> is <c>null</c>.</exception>
    internal TimelineController(
        IApplication app,
        LogStore? store,
        IDetailSource details,
        LogvuConfig config,
        IEditorHost host,
        Action<Action>? post = null,
        ITimelineSource? source = null,
        Comparison<RowKey>? compare = null,
        Action<EventFilter?, Action<FilterEdit?>>? editFilter = null,
        CarriedFilter? initialFilter = null,
        Action<string, TabConfigEditorOptions, Action<bool>>? editFile = null,
        Action<string, Action<(LogvuConfig? Value, string? Error)>>? reload = null,
        Action<string, string>? showError = null,
        Action? done = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (store is null && (source is null || compare is null)) throw new ArgumentException("A source and comparison are required without a store.");
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(host);

        _app = app;
        _store = store;
        _journal = store is null;
        _details = details;
        _config = config;
        _post = post ?? (action => app.Invoke(action));
        _editFilter = editFilter ?? ((current, done) => FilterDialog.Ask(app, _view, current, config.TimeZone, done));
        _host = host;
        _done = done;
        _editFile = editFile;
        _reload = reload ?? ((path, done) => LogvuHost.LoadConfig(app, _view, path, LogvuHost.TrustFor(app, _view, folders: null), done));
        _showError = showError ?? ((title, message) => Confirm.Error(app, _view, title, message));
        ITimelineSource timeline = source ?? new LogStoreTimelineSource(store!);
        _filter = initialFilter is { } carried
            ? carried.Filter
            : config.MinLevel is { } minLevel ? new EventFilter(new FilterSpec(MinLevel: minLevel)) : null;
        _model = new TimelineModel(timeline, Post, compare ?? store!.Compare);
        _view = new TimelineView(_model, config.TimeZone, config.Columns) { Placeholder = "Loading…" };
        _message = new MessageLine();
        _hintsLine = new HintsLine();
        _search = new SearchController(this, _view, _model, timeline, config.TimeZone, Post);
        _hintsLine.Follow(_search.Bar);
        WriteRaw = sequence => _app.Driver?.WriteRaw(sequence);
        Window = new MainWindow(Quit, _view, _message, _hintsLine, _search.Bar, HandleShortcut, _search.CancelScan);
    }

    /// <summary>
    /// Writes a raw sequence to the terminal. The application's driver by default; a test replaces it to capture the OSC 52 sequence of a copy.
    /// </summary>
    internal Action<string> WriteRaw { get; set; }

    /// <summary>The main window. Run it with the application.</summary>
    public MainWindow Window { get; }

    /// <summary>The timeline model. Its owner is the controller; the test seam reads it.</summary>
    internal TimelineModel Model => _model;

    /// <summary>The timeline view, the window's first content.</summary>
    internal TimelineView Timeline => _view;

    /// <summary>The detail view while an event is open, or <c>null</c> when the timeline is shown.</summary>
    internal DetailView? Detail => _detail?.View;

    /// <summary>
    /// The left part of the message line as last shown: the notice while one is shown, else the status. The status is the mode, the filter,
    /// the search and the problems of the set, or of the detail.
    /// </summary>
    internal string StatusLeft => _notice?.Text ?? _statusText;

    /// <summary>The right part of the message line as last shown: the live file's name and the page's day, or the event's file name in the detail.</summary>
    internal string StatusRight => _shownRight ?? string.Empty;

    /// <summary>
    /// The left part of the key hints on the last row of the window as last shown, as text: the hints of an active search first, then the
    /// keys. The row ends with <see cref="LogvuHints.Right"/>, which is not in this text.
    /// </summary>
    internal string StatusHints => _statusHints;

    /// <summary>The search of the timeline and the detail. Its bar is the window's search bar.</summary>
    internal SearchController Search => _search;

    /// <summary>The active filter of the timeline, or <c>null</c> when every event is shown.</summary>
    internal EventFilter? Filter => _filter;

    /// <summary>
    /// The config F4 reloaded, or <c>null</c>. Set when the controller is done after a reload; the host shows that set next.
    /// </summary>
    internal LogvuConfig? SwitchTo { get; private set; }

    /// <summary>
    /// The active filter at the moment F4 switched to a reloaded config, or <c>null</c> when no switch was made. The host carries it to the
    /// next set's controller as its <c>initialFilter</c>.
    /// </summary>
    internal CarriedFilter? SwitchFilter { get; private set; }

    /// <summary>
    /// Makes the controller the shown one: its store resumes, rescans the files and shows what was appended meanwhile.
    /// </summary>
    public void Activate() => _store?.Resume();

    /// <summary>
    /// Makes the controller hidden: its store pauses, so that a hidden tab reads nothing. The updates that arrived before the pause are
    /// still applied.
    /// </summary>
    public void Deactivate() => _store?.Pause();

    /// <summary>
    /// Subscribes to the store and to the model, focuses the timeline and starts the store. The store starts paused, until
    /// <see cref="Activate"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The store is already started.</exception>
    public void Start()
    {
        if (_store is not null) _store.Updated += OnStoreUpdated;
        _model.Changed += OnModelChanged;
        _view.ViewportRowsChanged += OnViewportRowsChanged;
        _view.OpenRequested += OpenDetail;
        _view.CopyRequested += CopySelection;
        _view.CopyEventRequested += CopyEvent;
        _view.SelectionChanged += RefreshStatus;
        _view.SetFocus();
        if (_store is not null)
        {
            _store.Pause();
            _store.Start();
        }
        else
        {
            _started = true;
            _model.Start(TimelineView.RowsFor(_view.Viewport.Height), _filter);
        }
        RefreshStatus();
    }

    /// <summary>
    /// Unsubscribes from the store and the model, and cancels an open detail read. Updates and reads that arrive after this one are
    /// ignored.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_store is not null) _store.Updated -= OnStoreUpdated;
        _model.Changed -= OnModelChanged;
        _view.ViewportRowsChanged -= OnViewportRowsChanged;
        _view.OpenRequested -= OpenDetail;
        _view.CopyRequested -= CopySelection;
        _view.CopyEventRequested -= CopyEvent;
        _view.SelectionChanged -= RefreshStatus;
        _search.StopScan();
        if (_detail is { } session)
        {
            _detail = null;
            session.Cancellation.Cancel();
        }
    }

    internal void JournalArrive(IReadOnlyList<EventRow> rows, RowKey? oldest)
    {
        if (_disposed || rows.Count == 0) return;
        if (oldest is not { } key || !_model.ExpireBefore(key)) _model.Arrive(rows, []);
        RefreshStatus();
    }

    internal void JournalPrepend() => _model.Reset();

    internal void JournalStatus(string message, bool error) => ShowNotice(message, error);

    internal sealed record VisualState(int Version, bool Paused, string? FileIdentity, long Offset, int ScreenRow = 0);
    private VisualState? _restoredVisualState;

    internal VisualState CaptureVisualState()
    {
        if (_restoredVisualState is { } pending) return pending;
        if (_model.Mode == TimelineMode.Follow) return new VisualState(1, false, null, 0);
        var key = _model.PendingPosition?.Key ?? _model.SelectedRow?.Key;
        var member = key is { } k ? _store?.Snapshot.Find(k.Generation) : null;
        return new VisualState(1, true, member?.Identity, key?.Offset ?? 0,
            _model.PendingPosition?.ScreenRow ?? Math.Max(0, _model.SelectedScreenRow));
    }

    internal void RestoreVisualState(VisualState state)
    {
        if (state.Version == 1 && state.Offset >= 0) _restoredVisualState = state;
    }

    internal static RowKey? ResolveVisualRow(VisualState saved, IEnumerable<MemberInfo> members)
    {
        if (!saved.Paused || saved.FileIdentity is null || saved.Offset < 0) return null;
        var member = members.FirstOrDefault(m => m.IsReadable && m.Identity == saved.FileIdentity);
        return member is not null && saved.Offset < member.ReadCursor ? new RowKey(member.Generation, saved.Offset) : null;
    }

    private void ApplyRestoredVisualState(CatalogSnapshot catalog)
    {
        var saved = _restoredVisualState;
        _restoredVisualState = null;
        if (saved is null || !saved.Paused) return;
        _model.Pause();
        if (ResolveVisualRow(saved, catalog.Ordered) is { } key) _model.JumpTo(key, saved.ScreenRow);
    }

    /// <summary>Runs on the store's worker thread. Hands the update to the UI thread.</summary>
    private void OnStoreUpdated(StoreUpdate update) => Post(() => Apply(update));

    /// <summary>Applies a store update on the UI thread.</summary>
    private void Apply(StoreUpdate update)
    {
        _storeStatus = update.Status;
        ShowNewGap(update.Status);
        if (!_started)
        {
            if (update.Batch.Initial || update.Resync)
            {
                _started = true;
                _model.Start(TimelineView.RowsFor(_view.Viewport.Height), _filter);
                ApplyRestoredVisualState(update.Snapshot);
            }

            RefreshStatus();
            return;
        }

        if (update.Resync || update.Batch.RingReset)
        {
            _model.Reset();
        }
        else
        {
            _model.Arrive(update.Batch.Added, update.Batch.Updated);
        }

        RefreshStatus();
    }

    /// <summary>
    /// Shows a gap that appeared since the last update for <see cref="GapShownFor"/>. A timeout on the UI thread hides it again, and a
    /// newer gap restarts the time: the timeout of an older gap does nothing.
    /// </summary>
    private void ShowNewGap(StoreStatus status)
    {
        RetentionGap? latest = status.Gaps.Count > 0 ? status.Gaps[^1] : null;
        if (latest is null || latest == _latestGap)
        {
            return;
        }

        _latestGap = latest;
        _gapShown = true;
        int epoch = ++_gapEpoch;
        _app.AddTimeout(GapShownFor, () =>
        {
            if (!_disposed && epoch == _gapEpoch)
            {
                _gapShown = false;
                RefreshStatus();
            }

            return false;
        });
    }

    private void OnModelChanged()
    {
        _view.SetNeedsDraw();
        UpdateHold();
        RefreshStatus();
    }

    /// <summary>
    /// Keeps the held page's dimming in step with the model. While the model holds a page that has not been timed yet, a timeout of
    /// <see cref="HeldDimAfter"/> is armed for that hold; when it fires, the page is dimmed if the same hold is still outstanding. A hold
    /// that settles first is never dimmed, and when the model holds nothing the page is not dimmed.
    /// </summary>
    private void UpdateHold()
    {
        if (!_model.IsHolding)
        {
            if (_view.DimHeld)
            {
                _view.DimHeld = false;
            }

            return;
        }

        int generation = _model.HoldGeneration;
        if (generation == _armedHold)
        {
            return;
        }

        _armedHold = generation;
        _app.AddTimeout(HeldDimAfter, () =>
        {
            if (!_disposed && _model.IsHolding && _model.HoldGeneration == generation)
            {
                _view.DimHeld = true;
            }

            return false;
        });
    }

    private void OnViewportRowsChanged(int rows)
    {
        if (_started && rows != _model.Height)
        {
            _model.Resize(rows);
        }
    }

    /// <summary>
    /// Opens the detail of the event at <paramref name="key"/>: pauses the timeline, shows the detail view with "Loading…", and starts the
    /// read. Does nothing while a detail is open.
    /// </summary>
    private void OpenDetail(RowKey key)
    {
        if (_disposed || _detail is not null)
        {
            return;
        }

        _model.Pause();
        _search.StopScan();
        var view = new DetailView { Placeholder = "Loading…" };
        var session = new DetailSession(key, view, new CancellationTokenSource());
        view.CloseRequested += CloseDetail;
        view.DocumentChanged += RefreshStatus;
        view.FilterRequested += FilterFromDetail;
        view.CopyRequested += CopyFromDetail;
        view.SelectionChanged += RefreshStatus;
        _detail = session;
        Window.SetContent(view);
        RefreshStatus();
        _ = LoadDetailAsync(session);
    }

    /// <summary>Reads the detail of an open event, and posts its arrival to the UI thread. A read that fails shows as unavailable.</summary>
    private async Task LoadDetailAsync(DetailSession session)
    {
        EventDetail detail;
        try
        {
            detail = await _details.ReadDetailAsync(session.Key, session.Cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (session.Cancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            detail = new EventDetail.Unavailable(session.Key, ex.Message);
        }

        Post(() => ShowDetail(session, detail));
    }

    /// <summary>Shows a read detail on the UI thread, unless the detail was closed or replaced since the read started.</summary>
    private void ShowDetail(DetailSession session, EventDetail detail)
    {
        if (!ReferenceEquals(_detail, session))
        {
            return;
        }

        session.Detail = detail;
        session.View.Load(detail, _config);
        _search.OnDetailLoaded(session.View);
        RefreshStatus();
    }

    /// <summary>
    /// Closes the open detail: cancels its read, shows the timeline again and disposes the detail view. The timeline keeps its model,
    /// so its rows, selection and viewport are as they were.
    /// </summary>
    private void CloseDetail()
    {
        if (_detail is not { } session)
        {
            return;
        }

        _detail = null;
        session.Cancellation.Cancel();
        Window.SetContent(_view);
        _search.OnDetailClosed();

        // The detail is still handling the key that closes it, so it is disposed once that has returned.
        Post(() => session.View.Dispose());
        RefreshStatus();
    }

    /// <summary>
    /// The keys the window routes when no focused view took them. Ctrl+P opens the command palette of the timeline or of the detail. In the
    /// timeline <c>f</c> opens the filter editor, <c>F</c> clears the filter, <c>=</c> or <c>+</c> raises the minimum level one step and
    /// <c>-</c> or <c>_</c> lowers it; the search's keys come after them. The detail handles its own <c>f</c>, so only the search's keys reach
    /// here while it is open.
    /// </summary>
    private bool HandleShortcut(Key key)
    {
        if (_journal && _detail is null && key == Key.F5)
        {
            LoadOlder?.Invoke();
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        if (!_journal && key == Key.O.WithCtrl)
        {
            _host.Browse();
            return true;
        }

        if (!_journal && key == Key.F4)
        {
            EditConfig();
            return true;
        }

        if (_detail is null)
        {
            if (IsPlain(key, 'f'))
            {
                OpenFilterEditor();
                return true;
            }

            if (IsPlain(key, 'F'))
            {
                ClearFilter();
                return true;
            }

            if (IsPlain(key, '=') || IsPlain(key, '+'))
            {
                ChangeMinLevel(direction: 1);
                return true;
            }

            if (IsPlain(key, '-') || IsPlain(key, '_'))
            {
                ChangeMinLevel(direction: -1);
                return true;
            }
        }

        return _search.HandleShortcut(key);
    }

    /// <summary>Ctrl+Q: quits the host.</summary>
    private void Quit() => _host.Quit();

    /// <summary>
    /// F4: edits the config in cfgedit, in the tab in place of the timeline. A config file that no longer exists is a notice on the message line, and
    /// nothing else happens. The editor's closed callback is <see cref="FinishEdit"/>.
    /// </summary>
    private void EditConfig()
    {
        if (_disposed || _editFile is null)
        {
            return;
        }

        string path = _config.ConfigPath;
        if (!File.Exists(path))
        {
            ShowNotice($"{Path.GetFileName(path)} no longer exists.", error: true);
            return;
        }

        try
        {
            _editFile(path, LogvuHost.EditOptions(_check, Path.GetFileName(path)), saved => FinishEdit(path, saved));
        }
        catch (CfgeditException ex)
        {
            _showError("Edit config", ex.Message);
        }
    }

    /// <summary>
    /// The editor of the config has gone (see <see cref="EditConfig"/>). When it saved, the config is loaded again: a load that fails shows its error
    /// (a cancelled load shows nothing) and the timeline keeps running. One that loads is kept in <see cref="SwitchTo"/> with the active filter, and
    /// the controller is done. A callback that arrives after the controller was disposed does nothing.
    /// </summary>
    private void FinishEdit(string path, bool saved)
    {
        if (_disposed || !saved)
        {
            return;
        }

        _reload(path, result =>
        {
            // The load may have waited for a dialog of the tab, so the controller may have been disposed since.
            if (_disposed)
            {
                return;
            }

            (LogvuConfig? config, string? error) = result;
            if (error is not null)
            {
                _showError("Configuration", error);
                return;
            }

            if (config is null)
            {
                return;
            }

            SwitchFilter = new CarriedFilter(_filter);
            SwitchTo = config;
            _done?.Invoke();
        });
    }

    /// <summary>
    /// Opens the filter editor over the active filter, in the timeline. Apply replaces the filter; Cancel and Esc keep it. The timeline keeps
    /// its selection and viewport when the filter changes.
    /// </summary>
    private void OpenFilterEditor()
    {
        if (_disposed || _detail is not null)
        {
            return;
        }

        // The editor is in the timeline's tab. Its answer applies when it closes, unless the controller was disposed meanwhile.
        _editFilter(_filter, edit =>
        {
            if (_disposed)
            {
                return;
            }

            _view.SetFocus();
            if (edit is { } applied)
            {
                ApplyFilter(applied.Filter);
            }
            else
            {
                RefreshStatus();
            }
        });
    }

    /// <summary>
    /// Makes <paramref name="filter"/> the active filter, or none for <c>null</c>: the model reloads with it, and a running search is cancelled,
    /// since it was started with the filter it replaces.
    /// </summary>
    private void ApplyFilter(EventFilter? filter)
    {
        _filter = filter;
        _notice = null;
        _noticeEpoch++;
        if (_search.IsScanning)
        {
            _search.CancelScan();
        }

        _model.SetFilter(filter);
        RefreshStatus();
    }

    /// <summary>Clears the active filter, as <c>F</c> does in the timeline, and says so on the message line.</summary>
    private void ClearFilter()
    {
        if (_disposed)
        {
            return;
        }

        ApplyFilter(null);
        ShowNotice(FilterMessages.Cleared);
    }

    /// <summary>
    /// Steps the filter's minimum level one step up (<paramref name="direction"/> above zero) or down, as <see cref="FilterForm.StepMinLevel"/>
    /// gives it. The other predicates of the filter are kept. At an end the filter is not changed and not applied again. A minimum shows in
    /// the active filter's description; when no minimum is left, a notice says so.
    /// </summary>
    /// <param name="direction">Above zero to raise the minimum level, below zero to lower it.</param>
    private void ChangeMinLevel(int direction)
    {
        if (_disposed)
        {
            return;
        }

        LogLevel? current = _filter?.MinLevel;
        LogLevel? next = FilterForm.StepMinLevel(current, direction);
        if (next != current)
        {
            ApplyFilter(FilterForm.WithMinLevel(_filter, next));
        }

        if (next is null)
        {
            ShowNotice(FilterMessages.AnyLevel);
        }
    }

    /// <summary>
    /// Filters on the field under the cursor of the detail: the predicate is added to the active filter, the detail closes, and the timeline
    /// shows the filter. A line that is not a field only shows a notice, and the detail stays open.
    /// </summary>
    /// <param name="line">The line under the cursor.</param>
    private void FilterFromDetail(DetailLine line)
    {
        if (_disposed || _detail is null)
        {
            return;
        }

        if (FilterForm.FieldPredicateOf(line) is not { } predicate)
        {
            ShowNotice(FilterMessages.NotAField);
            return;
        }

        EventFilter filter = FilterForm.Extend(_filter, predicate);
        CloseDetail();
        ApplyFilter(filter);
    }

    /// <summary>Copies the text a detail asked to copy (its selection, or its cursor line), and reports the number of characters copied.</summary>
    /// <param name="text">The text to copy.</param>
    private void CopyFromDetail(string text)
    {
        if (_disposed || _detail is null)
        {
            return;
        }

        CopyToClipboard(text, $"Copied {TextSelection.CharacterCount(text)} characters");
    }

    /// <summary>Copies the timeline's selected text, and reports its number of characters. Nothing is copied while a detail is open.</summary>
    /// <param name="text">The selected text.</param>
    private void CopySelection(string text)
    {
        if (_disposed || _detail is not null)
        {
            return;
        }

        CopyToClipboard(text, $"Copied {TextSelection.CharacterCount(text)} characters");
    }

    /// <summary>
    /// Copies the whole event at <paramref name="key"/>, as its detail shows it with everything expanded. The read runs off the UI thread and
    /// its result is copied on the UI thread.
    /// </summary>
    /// <param name="key">The key of the selected event.</param>
    private void CopyEvent(RowKey key)
    {
        if (_disposed)
        {
            return;
        }

        _ = CopyEventAsync(key);
    }

    /// <summary>Reads the event for a copy, and posts its arrival to the UI thread. A read that fails shows as unavailable.</summary>
    private async Task CopyEventAsync(RowKey key)
    {
        EventDetail detail;
        try
        {
            detail = await _details.ReadDetailAsync(key, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            detail = new EventDetail.Unavailable(key, ex.Message);
        }

        Post(() => CopyDetail(detail));
    }

    /// <summary>
    /// Copies an event's text: every line of its document with all nodes and folds expanded, in the structured view, with the indentation the
    /// lines share removed. An unavailable event shows its reason as a notice instead.
    /// </summary>
    private void CopyDetail(EventDetail detail)
    {
        if (detail is EventDetail.Unavailable unavailable)
        {
            ShowNotice(unavailable.Reason, error: true);
            return;
        }

        DetailDocument document = DetailDocument.Build(detail, _config, DetailOptions.Default);
        string text = CopyText.Unindent(string.Join('\n', document.FullLines.Select(line => line.Text)));
        CopyToClipboard(text, $"Copied {TextSelection.CharacterCount(text)} characters");
    }

    /// <summary>
    /// Writes the text to the system clipboard with OSC 52 and shows <paramref name="successMessage"/> as a notice. Text over
    /// <see cref="Osc52.MaxBytes"/> is not copied, and the notice says so.
    /// </summary>
    /// <param name="text">The text to copy.</param>
    /// <param name="successMessage">The notice shown once the text is copied.</param>
    internal void CopyToClipboard(string text, string successMessage)
    {
        if (!Osc52.Fits(text))
        {
            ShowNotice("Selection too large to copy", error: true);
            return;
        }

        WriteRaw(Osc52.Build(text));
        ShowNotice(successMessage);
    }

    /// <summary>
    /// Shows a notice in place of the status on the message line, for <see cref="NoticeShownFor"/>; the status comes back after it. A newer notice
    /// restarts the time. The notice is an error when it reports a failure, and then it is drawn in the error colour.
    /// </summary>
    /// <param name="text">The notice.</param>
    /// <param name="error">Whether the notice reports a failure.</param>
    private void ShowNotice(string text, bool error = false)
    {
        _notice = new Notice(text, error);
        int epoch = ++_noticeEpoch;
        _app.AddTimeout(NoticeShownFor, () =>
        {
            if (!_disposed && epoch == _noticeEpoch)
            {
                _notice = null;
                RefreshStatus();
            }

            return false;
        });
        RefreshStatus();
    }

    private static bool IsPlain(Key key, char ch) => !key.IsCtrl && !key.IsAlt && key.AsRune.Value == ch;

    /// <summary>
    /// Runs a continuation on the UI thread. Work posted after the application stopped is dropped, and so is work that runs after this
    /// controller was disposed: the controller is disposed while its store may still be posting updates.
    /// </summary>
    private void Post(Action action)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            _post(() =>
            {
                if (!_disposed)
                {
                    action();
                }
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The application has stopped or been disposed; there is nothing left to update.
        }
    }

    /// <summary>
    /// Refreshes the lines: the message line gets the status and its right part, or the notice in place of the status while one is shown, and the
    /// hints on the last row get the keys. The hints name the keys of the matches first while a query is active. A row is only set, and so only
    /// drawn, when its text changed.
    /// </summary>
    private void RefreshStatus()
    {
        bool inDetail = _detail is not null;
        _view.Placeholder = BodyText();
        (string left, string right) = _detail is { } session ? (DetailLeft(session, _search.Status), DetailRight(session)) : (LeftText(), TimelineRight());
        _statusText = left;
        if (left != _shownLeft)
        {
            _shownLeft = left;
            _message.SetStatus(left);
        }

        if (right != _shownRight)
        {
            _shownRight = right;
            _message.SetPosition(right);
        }

        if (!Equals(_notice, _shownNotice))
        {
            _shownNotice = _notice;
            if (_notice is { } notice)
            {
                _message.ShowMessage(notice.Text, notice.Error);
            }
            else
            {
                _message.ClearMessage();
            }
        }

        Hint keys = _detail is { } open
            ? (_journal ? LogvuHints.JournalDetail(open.View.HasSelection) : (open.View.HasSelection ? LogvuHints.DetailSelection : LogvuHints.Detail))
            : (_journal ? LogvuHints.JournalTimeline(_view.HasSelection) : LogvuHints.TimelineFor(_view.HasSelection));
        Hint hints = _search.KeyHint(inDetail) is { } search ? KeyHints.Join(search, keys) : keys;
        _statusHints = hints.Text;
        _hintsLine.Show(hints, LogvuHints.Right);
    }

    /// <summary>
    /// Ctrl+P: shows the palette, and runs the command chosen. While the search field has the focus, the focus first goes to the content (the
    /// open detail, or else the timeline), so the commands are the content's and the chosen key does not type into the field; cancelling gives
    /// the focus back to the field.
    /// </summary>
    private void ShowPalette() => CommandPalette.Show(_app, _search.Bar, ((ISearchHost)this).FocusContent, PaletteCommands);

    /// <summary>Commands of the host of a journal, listed after its own.</summary>
    internal Func<IEnumerable<PaletteCommand>>? HostCommands { get; set; }

    /// <summary>The commands of the palette: those of the open detail, or else those of the timeline.</summary>
    private IReadOnlyList<PaletteCommand> PaletteCommands()
    {
        IReadOnlyList<PaletteCommand> commands = _detail is { } session
            ? LogvuHints.DetailCommands(session.View.HasSelection)
            : LogvuHints.TimelineCommands(_view.HasSelection);
        if (!_journal) return commands;
        var journal = commands.Where(c => c.Key != Key.F4 && c.Key != Key.O.WithCtrl).ToList();
        if (_detail is null) journal.Insert(0, new PaletteCommand("Load older", Key.F5, "F5"));
        journal.AddRange(HostCommands?.Invoke() ?? []);
        return journal;
    }

    DetailView? ISearchHost.Detail => _detail?.View;

    IRowFilter? ISearchHost.Filter => _filter;

    void ISearchHost.ShowSearchBar(bool open) => Window.ShowSearchBar(open);

    void ISearchHost.FocusContent()
    {
        View content = _detail is { } session ? session.View : _view;
        content.SetFocus();
    }

    void ISearchHost.RefreshStatus() => RefreshStatus();

    /// <summary>
    /// The left part of the message line of the detail: <c>DETAIL</c>, then <c>raw</c> in the raw view and <c>truncated</c> for a cut event, and
    /// last the search's status. An unavailable event shows only <c>DETAIL</c>.
    /// </summary>
    private static string DetailLeft(DetailSession session, string? search)
    {
        var parts = new List<string> { "DETAIL" };
        if (session.Detail is EventDetail.Loaded loaded)
        {
            if (session.View.Document is { } document && document.Options.Raw)
            {
                parts.Add("raw");
            }

            if (loaded.Truncated)
            {
                parts.Add("truncated");
            }
        }

        if (search is not null)
        {
            parts.Add(search);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>The right part of the message line of the detail: the file name of the event, once it is loaded.</summary>
    private static string DetailRight(DetailSession session) =>
        session.Detail is EventDetail.Loaded loaded ? Path.GetFileName(loaded.Path) : string.Empty;

    /// <summary>
    /// The right part of the message line of the timeline: the live file's name and the day of the page, two spaces apart, each only when known.
    /// </summary>
    private string TimelineRight()
    {
        var parts = new List<string>();
        if (_storeStatus?.LiveMemberName is { } live)
        {
            parts.Add(live);
        }

        if (TimelineLayout.PageDate(_model.ShownRows, _config.TimeZone) is { } day)
        {
            parts.Add(day);
        }

        return string.Join("  ", parts);
    }

    /// <summary>The left part of the message line: the mode, the filter, the scan or the matches, the search and the latest problem.</summary>
    private string LeftText()
    {
        if (!_started)
        {
            return "Loading…";
        }

        var parts = new List<string> { ModeText() };
        if (_filter is { } filter)
        {
            parts.Add(FilterMessages.Active(filter.Describe()));
        }

        if (_model.IsScanning)
        {
            parts.Add(FilterMessages.Scanning(_model.ScannedBytes));
        }
        else if (_model.NoMatches)
        {
            parts.Add(FilterMessages.NoMatches);
        }

        if (_model.FilterTimedOut)
        {
            parts.Add(FilterMessages.TimedOut);
        }

        if (_search.Status is { } search)
        {
            parts.Add(search);
        }

        if (Problem(_storeStatus, _gapShown) is { } problem)
        {
            parts.Add(problem);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// The text of the timeline's body while it has no rows: why there is none. A filter that matched nothing says so, a scan in progress
    /// says that it is scanning, and only otherwise does the timeline wait for events.
    /// </summary>
    private string BodyText()
    {
        if (!_started)
        {
            return "Loading…";
        }

        if (_model.NoMatches)
        {
            return FilterMessages.NoMatches;
        }

        if (_model.IsScanning)
        {
            return "Scanning…";
        }

        return "Waiting for events…";
    }

    private string ModeText()
    {
        if (_model.Mode == TimelineMode.Follow)
        {
            return "FOLLOW";
        }

        if (_model.HasUnseenArrivals)
        {
            return "PAUSED · " + FilterMessages.NewEvents;
        }

        return _model.NewCount > 0 ? $"PAUSED · {_model.NewCount} new" : "PAUSED";
    }

    /// <summary>
    /// The most important problem of the store, short: the directory error first, since it is current; then the latest read error,
    /// the latest retention gap while it is shown, and the latest failure. The store lists read errors only while they are current.
    /// </summary>
    private static string? Problem(StoreStatus? status, bool showGap)
    {
        if (status is null)
        {
            return null;
        }

        if (status.DirectoryError is { } directory)
        {
            return "directory: " + directory;
        }

        if (status.RecentErrors.Count > 0)
        {
            MemberReadError error = status.RecentErrors[^1];
            return $"{Path.GetFileName(error.Path)}: {error.Message}";
        }

        if (showGap && status.Gaps.Count > 0)
        {
            RetentionGap gap = status.Gaps[^1];
            return $"gap: {gap.Name} lost {gap.LostBytes} bytes";
        }

        return status.RecentFailures.Count > 0 ? status.RecentFailures[^1] : null;
    }

    /// <summary>A notice shown in place of the status on the message line: its text, and whether it reports a failure.</summary>
    /// <param name="Text">The text of the notice.</param>
    /// <param name="Error">Whether the notice reports a failure, which the message line draws in the error colour.</param>
    private sealed record Notice(string Text, bool Error);

    /// <summary>The detail open in the window: its event, its view, the read's cancellation, and the detail once it has arrived.</summary>
    private sealed class DetailSession
    {
        public DetailSession(RowKey key, DetailView view, CancellationTokenSource cancellation)
        {
            Key = key;
            View = view;
            Cancellation = cancellation;
        }

        /// <summary>The key of the event.</summary>
        public RowKey Key { get; }

        /// <summary>The detail view showing the event.</summary>
        public DetailView View { get; }

        /// <summary>Cancels the read. Cancelled when the detail is closed.</summary>
        public CancellationTokenSource Cancellation { get; }

        /// <summary>The detail once it has arrived, or <c>null</c> while it is loading.</summary>
        public EventDetail? Detail { get; set; }
    }
}
