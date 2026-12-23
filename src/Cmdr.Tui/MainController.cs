using System.IO;
using System.Threading;
using Cfgedit.Core;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Cmdr.Core.Processes;
using Cmdr.Core.Session;
using Shared.Core;
using Shared.Processes;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Session = Cmdr.Core.Session.Session;

namespace Cmdr.Tui;

/// <summary>
/// Builds the main window and applies the key rules of the command list. All behaviour is delegated to the session and
/// <see cref="Selection"/>; this class only maps keys to actions, shows dialogs and messages, and keeps the views in step.
/// </summary>
/// <remarks>
/// Session events arrive on any thread. Handlers marshal to the UI thread with <see cref="IApplication.Invoke(Action)"/>.
/// Views are touched on the UI thread only.
/// </remarks>
internal sealed class MainController : IDisposable, IListSearchHost
{
    private static readonly TimeSpan MessageDuration = TimeSpan.FromSeconds(5);
    // The hint bar's texts and the command palette's commands are built by PaletteCommands from one ActionState (see CurrentActionState).
    private const string EditOnlyMessage = "Press Alt+E for edit mode to change groups and commands.";
    private const string RunOnlyMessage = "Press Alt+E for run mode to start or stop commands.";
    private const string AlreadyPreparingMessage = "Environment scripts are already running for this start";
    private const string AlreadyListingMessage = "Input values are already being listed for this start";
    private const string ListingStatus = "Listing input values…";
    private const string ListTitle = "Commands";
    private const string PreparingReason = "environment scripts are running.";
    private const string ListingReason = "input values are being listed.";
    private const string PreparingRefusal = "Cannot switch to edit mode: " + PreparingReason;
    private const string StartCancelledMessage = "Start cancelled";
    // The top row is its header and the list's lines: at least the header and three lines of content, and at most 60% of the window.
    private const int TopRowMinHeight = 4;
    private const int TopRowMaxPercent = 60;

    private readonly IApplication _app;
    private readonly Session _session;
    private readonly int _uiThreadId = Environment.CurrentManagedThreadId;
    private readonly Selection _selection = new();
    private readonly CommandListSource _source;

    // The environment script preparations and the input listings in progress, UI thread only (see StartPreparation and StartListing).
    // Several may run at once.
    private readonly List<ActivePreparation> _preparations = new();

    // True while the host's close is being asked about (see AskToClose). The completions that arrive meanwhile wait in _deferredCompletions.
    private bool _quitting;
    private readonly List<Action> _deferredCompletions = new();
    private int _refreshPending;
    private volatile bool _closed;
    private bool _loadErrorsShown;
    private string? _shownHints;
    private string? _shownStatus;
    private string? _shownPosition;
    private bool _maximized;

    // Files and groups collapsed in the list, by key (a ConfigSource or a GroupEntry, see TreeRows.KeyOf). UI state only: not saved,
    // and not part of the session. Compared by identity.
    private readonly HashSet<object> _collapsed = new(ReferenceEqualityComparer.Instance);

    // Files and groups the list search expanded to reveal a match. Closing the search collapses them again (see RestoreSearchCollapsed).
    private readonly HashSet<object> _searchExpanded = new(ReferenceEqualityComparer.Instance);
    private ListSearchTarget _listSearch = null!;

    // The search bar's target: the pane that had the focus when the bar opened, while the bar is open. Null while it is closed.
    private View? _searchPane;
    private SearchPattern? _searchPattern;

    // The last query with non-empty text, reopened by F3 and '/'. Its option flags follow the bar when it closes (see CloseSearch).
    private SearchQuery _lastQuery = new(string.Empty, false, false, false);

    // The rows shown: the session's rows without the commands of collapsed groups.
    private IReadOnlyList<ListRow> _rows = Array.Empty<ListRow>();
    private object? _shownKey;
    private string? _outputTitle;
    private string? _detailsTitle;

    // The message shown on the message line, or null when none is (see ShowMessage), and when it expires.
    private string? _message;
    private DateTimeOffset _messageUntil;

    private Window _window = null!;
    private PaneHeader _listHeader = null!;
    private CommandListView _list = null!;
    private PaneDivider _divider = null!;
    private PaneHeader _detailsHeader = null!;
    private DetailsView _details = null!;
    private PaneHeader _outputHeader = null!;
    private OutputView _output = null!;
    private HintsLine _hints = null!;
    private MessageLine _messageLine = null!;
    private SearchBar _searchBar = null!;

    // F4 (see EditInCfgedit): the editor, or null when the controller has none (only tests make such a controller), and the one check the window
    // keeps (its base-file cache lives as long as the window).
    private readonly Action<string, TabConfigEditorOptions, Action<bool>>? _editFile;
    private readonly CmdrConfigCheck _check = new();
    private readonly EditDialogs _dialogs;

    // The host of the window, the editor host (termex) whose tab shows it: Ctrl+Q and Ctrl+O go to the host, and the window never stops the application.
    private readonly IEditorHost _host;

    // The end of the controller: the host's callback, which ends the window's tab (see CommandEditorSession). Null for none.
    private readonly Action _done;

    // False while the window is hidden (see Deactivate): the ticks then draw and expire nothing.
    private bool _active;

    // The close a host asked about (see AskToClose): its quit flow, and the answer about the running commands. Null when no close is in progress.
    private QuitFlow? _closeFlow;
    private QuitFlow.RunningChoice? _closeChoice;

    /// <summary>
    /// Creates the controller for a session in the main window, which is a tab of <paramref name="host"/>. <paramref name="editFile"/> shows the
    /// editor for a file (F4), and calls its closed callback; null means F4 does nothing. Tests pass their own.
    /// </summary>
    /// <param name="host">
    /// The editor host (termex) whose tab shows the window. Ctrl+Q and Ctrl+O go to it (Quit, Browse), and the window never stops the application.
    /// The controller is active only after <see cref="Activate"/>.
    /// </param>
    /// <param name="dialogs">The dialogs the edit flow shows, or null for the shared ones. Tests pass their own, so that they need no modal dialog.</param>
    /// <param name="done">
    /// Called when the window is done: after an F4 save that loaded a successor (see <see cref="Successor"/>). Null for none, which tests use.
    /// </param>
    internal MainController(
        IApplication app,
        Session session,
        IEditorHost host,
        Action<string, TabConfigEditorOptions, Action<bool>>? editFile = null,
        EditDialogs? dialogs = null,
        Action? done = null)
    {
        _app = app;
        _session = session;
        _source = new CommandListSource(
            _selection,
            _collapsed,
            IsPreparing,
            entry => !IsEditMode && _session.IsStartBlocked(entry),
            group => !IsEditMode && _session.IsStartBlocked(group));
        _editFile = editFile;
        _dialogs = dialogs ?? new EditDialogs(
            (title, message, choices) => Confirm.Choose(app, title, message, choices),
            (title, message) => Confirm.Error(app, _window, title, message),
            (title, message, choices, chosen) => Confirm.Choose(app, _window, title, message, choices, chosen));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _done = done ?? (() => { });
    }

    /// <summary>
    /// The dialogs of the edit flow. <see cref="Choose"/> is the synchronous choice of the close flow (<see cref="QuitFlow"/>), which is
    /// application-modal by design: the index of the button, or null when cancelled. <see cref="ChooseIn"/> is the same question in cmdr's
    /// tab, and gives the answer to a callback. <see cref="ShowError"/> is an error box in cmdr's tab.
    /// </summary>
    internal sealed record EditDialogs(
        Func<string, string, string[], int?> Choose,
        Action<string, string> ShowError,
        Action<string, string, string[], Action<int?>> ChooseIn);

    /// <summary>
    /// The place of a row in the list, for the selection to survive a reload: a file row by its path, a group or a command by the names from the top
    /// down (the group names, then the command's own name).
    /// </summary>
    internal sealed record RowPath(string? FilePath, IReadOnlyList<string> Names)
    {
        /// <summary>The path of the row, or null for no row.</summary>
        public static RowPath? Of(ListRow? row) => row switch
        {
            FileRow file => new RowPath(file.Source.Path, Array.Empty<string>()),
            GroupRow group => new RowPath(null, NamesOf(group.Group)),
            CommandRow command => new RowPath(null, NamesOf(command.Entry)),
            _ => null,
        };

        /// <summary>Whether the two paths name the same row.</summary>
        public bool Matches(RowPath other) => FilePath == other.FilePath && Names.SequenceEqual(other.Names);

        private static IReadOnlyList<string> NamesOf(ItemEntry item) =>
            [.. GroupTree.ChainTo(item.Parent).Select(group => group.Name), item.Name];
    }

    /// <summary>
    /// The options cmdr gives the editor of a file in its tab: the name "cmdr", its schema, the given check, the back place "commands", and the
    /// file's label. Used by F4 in the window (see <see cref="EditInCfgedit"/>).
    /// </summary>
    internal static TabConfigEditorOptions EditOptions(CmdrConfigCheck check, string fileLabel) =>
        new("cmdr", new Uri(CmdrConfig.SchemaUri), [check], "commands", fileLabel);

    /// <summary>
    /// The session a save in the hosted editor (F4) loaded, when the window stopped for it; null otherwise. The host shows the main window again
    /// for it, in the same mode (see TuiHost).
    /// </summary>
    public Session? Successor { get; private set; }

    /// <summary>The focused row when <see cref="Successor"/> was set, for <see cref="SelectPath"/> on the new window.</summary>
    public RowPath? SuccessorSelection { get; private set; }

    /// <summary>The main window. Valid after construction.</summary>
    public Window Window => _window;

    /// <summary>
    /// Focuses the row at <paramref name="path"/> when the session has it (see <see cref="RowPath"/>); otherwise the focus stays where it is.
    /// Hidden rows are reached through their group's header, as <see cref="FocusKey"/> does. Call after <see cref="Build"/>.
    /// </summary>
    public void SelectPath(RowPath path)
    {
        ArgumentNullException.ThrowIfNull(path);

        foreach (ListRow row in _session.BuildRows())
        {
            if (RowPath.Of(row) is { } candidate && candidate.Matches(path))
            {
                FocusKey(TreeRows.KeyOf(row));
                return;
            }
        }
    }

    internal sealed record VisualState(int Version, RowPath? Selected, RowPath[]? Collapsed, int Scroll, bool Maximized, string? Panel = null);

    internal VisualState CaptureVisualState() => new(1, RowPath.Of(FocusedRow),
        _session.BuildRows().Where(row => row is FileRow or GroupRow)
            .Where(row => _collapsed.Contains(TreeRows.KeyOf(row)))
            .Select(row => RowPath.Of(row)!).ToArray(), _list.Viewport.Y, _maximized, _details.HasFocus ? "details" : _output.HasFocus ? "output" : "list");

    private string? _restoredPanel;

    internal void RestoreVisualState(VisualState state)
    {
        if (state.Version != 1 || state.Collapsed is null || state.Collapsed.Any(p => p is null || p.Names is null)) return;
        _restoredPanel = state.Panel;
        _maximized = state.Maximized && !IsEditMode;
        ApplyLayout();
        _collapsed.Clear();
        foreach (ListRow row in _session.BuildRows())
            if (row is FileRow or GroupRow && RowPath.Of(row) is { } path && state.Collapsed.Any(path.Matches))
                _collapsed.Add(TreeRows.KeyOf(row));
        RebuildRows();
        if (state.Selected is { Names: not null } selected) SelectPath(selected);
        int top = Math.Clamp(state.Scroll, 0, Math.Max(0, _source.Lines.Count - Math.Max(1, _list.Viewport.Height)));
        _list.ScrollVertical(top - _list.Viewport.Y);
    }

    internal void RestoreVisualFocus()
    {
        string? panel = _restoredPanel;
        _restoredPanel = null;
        if (panel == "details" && !_maximized) _details.SetFocus();
        else if (panel == "output" && !IsEditMode) _output.SetFocus();
    }

    /// <summary>Creates the views, subscribes to the session and builds the rows.</summary>
    public void Build()
    {
        // The panes have no boxes: each has a one-row header, and the list and the details are divided by a column. The bottom rows are the
        // message line above the hints, with the output search above both. The layout is set in ApplyLayout. The widths and
        // heights are functions of the window, which is created first.
        _window = new MainWindow(this) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };

        _listHeader = new PaneHeader(() => _list.SetFocus()) { HeaderTitle = ListTitle, X = 0, Y = 0, Height = 1, Width = Dim.Func(ListWidth, _window) };
        _list = new CommandListView(this, _source)
        {
            X = 0,
            Y = Pos.Bottom(_listHeader),
            Width = Dim.Func(ListWidth, _window),
            TabStop = TabBehavior.TabStop,
        };
        _listSearch = new ListSearchTarget(this, _source);
        _list.HasFocusChanged += (_, _) => _listHeader.PaneFocused = _list.HasFocus;

        _divider = new PaneDivider { X = Pos.Right(_list), Y = 0, Width = 1 };

        _detailsHeader = new PaneHeader(() => _details.SetFocus()) { HeaderTitle = string.Empty, X = Pos.Right(_divider), Y = 0, Width = Dim.Fill(), Height = 1 };
        _details = new DetailsView(this) { X = Pos.Right(_divider), Y = Pos.Bottom(_detailsHeader), Width = Dim.Fill() };
        _details.HasFocusChanged += (_, _) => _detailsHeader.PaneFocused = _details.HasFocus;

        // The output has no box either: its header stands above it, and the output takes the rows below. The divider's column, where the
        // output header meets it, is read at each draw.
        _outputHeader = new PaneHeader(() => _output.SetFocus(), JunctionColumn) { HeaderTitle = "Output", X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _output = new OutputView(this) { X = 0, Y = Pos.Bottom(_outputHeader), Width = Dim.Fill() };

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _messageLine = new MessageLine { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };

        // ApplyLayout places the search bar below the headers or at the foot of the output pane.
        _searchBar = new SearchBar { X = 0, Y = Pos.AnchorEnd(3), Width = Dim.Fill(), Height = 1, Visible = false };
        _hints.Follow(_searchBar);
        _searchBar.QueryChanged += OnSearchQueryChanged;
        _searchBar.FocusPaneRequested += FocusSearchPane;
        _searchBar.Closed += CloseSearch;
        _searchBar.FindRequested += FindNext;
        ShowHints();

        _window.Add(_listHeader, _list, _divider, _detailsHeader, _details, _outputHeader, _output, _hints, _messageLine, _searchBar);
        ApplyLayout();

        // Groups marked expanded: false start collapsed. Only here, at load; the list's state is not written back.
        foreach (GroupEntry group in TreeRows.InitiallyCollapsed(_session.AllGroups))
        {
            _collapsed.Add(group);
        }

        _session.EntryChanged += OnEntryChanged;
        _session.StructureChanged += OnStructureChanged;
        RebuildRows();
    }

    /// <summary>Starts the timers and focuses the list. Call after <see cref="Build"/>, before the application runs.</summary>
    public void Start()
    {
        _app.AddTimeout(TimeSpan.FromMilliseconds(100), OnFastTick);
        _app.AddTimeout(TimeSpan.FromSeconds(1), OnSlowTick);
        _list.SetFocus();
    }

    /// <summary>
    /// Makes a hosted controller the shown one. Its refreshes are done at once, as the ticks would have done them. A message still shown gets its full
    /// time from now, so that the time spent hidden does not use it up. The completions of input listings that arrived meanwhile run now (see <see cref="CompletePreparation"/>).
    /// </summary>
    public void Activate()
    {
        _active = true;
        if (_message is not null)
        {
            _messageUntil = DateTimeOffset.UtcNow + MessageDuration;
        }

        RefreshFastState();
        RunDeferredCompletions();
    }

    /// <summary>
    /// Makes a hosted controller hidden. The ticks keep running, but draw nothing, expire no message and show no load error until <see cref="Activate"/>.
    /// The model is kept up to date meanwhile.
    /// </summary>
    public void Deactivate() => _active = false;

    /// <summary>
    /// Cancels the environment script preparations in progress, unsubscribes from the session and stops marshalling to the UI. Call before the
    /// application is disposed. Their completions are ignored from now on.
    /// </summary>
    public void Dispose()
    {
        _closed = true;
        CancelAllPreparations();
        _preparations.Clear();
        _session.EntryChanged -= OnEntryChanged;
        _session.StructureChanged -= OnStructureChanged;
    }

    /// <summary>Keys handled everywhere in the main window. Returns true when handled.</summary>
    public bool OnGlobalKey(Key key)
    {
        if (key == Key.Q.WithCtrl)
        {
            _host.Quit();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            _host.Browse();
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        if (key == Key.S.WithCtrl)
        {
            Save();
            return true;
        }

        if (key == Key.E.WithAlt)
        {
            SwitchMode();
            return true;
        }

        if (key == Key.F4)
        {
            EditInCfgedit();
            return true;
        }

        if (IsMaximizeKey(key))
        {
            ToggleMaximized();
            return true;
        }

        if (IsSearchKey(key))
        {
            OpenSearch();
            return true;
        }

        if (key == Key.F3)
        {
            return OnFindKey(backward: false);
        }

        if (key == Key.F3.WithShift)
        {
            return OnFindKey(backward: true);
        }

        // n and N are F3 and Shift+F3 in the panes. In the search bar's field the keys type text, and the field takes them first.
        if (IsPlain(key, 'n'))
        {
            return OnFindKey(backward: false);
        }

        if (IsPlain(key, 'N'))
        {
            return OnFindKey(backward: true);
        }

        return false;
    }

    /// <summary>'/' without Ctrl or Alt, and Ctrl+F: both open the search bar, see <see cref="OpenSearch"/>.</summary>
    private static bool IsSearchKey(Key key) => key == Key.F.WithCtrl || (!key.IsCtrl && !key.IsAlt && key.AsRune.Value == '/');

    /// <summary>
    /// '+' and '=' are one key on most keyboards. Both are accepted, with or without Shift: the driver reports the rune
    /// either way, and <see cref="Key.AsRune"/> resolves the shifted form.
    /// </summary>
    private static bool IsMaximizeKey(Key key) => !key.IsCtrl && !key.IsAlt && key.AsRune.Value is '+' or '=';

    /// <summary>
    /// Shows the output pane over the whole area above the bottom rows and hides the list and the info pane, or restores
    /// the normal layout. Focus on a hidden pane moves to the output first; otherwise it stays where it is. There is no output
    /// pane in edit mode, so the key does nothing there.
    /// </summary>
    private void ToggleMaximized()
    {
        if (IsEditMode)
        {
            return;
        }

        if (!_maximized && (_list.HasFocus || _details.HasFocus))
        {
            _output.SetFocus();
        }

        _maximized = !_maximized;
        ApplyLayout();
    }

    /// <summary>
    /// Lays out the main window for the session's mode, the maximize state and the search bar. Run mode: the top row (the list, the divider and the
    /// details, each with its header) is as tall as the list needs, with the output header and the output below it; maximized, the output alone
    /// takes the area, with no divider and no junction on its header. Edit mode: no output pane, and the top row fills the area above the bottom
    /// rows. The bottom rows are the hints and message line; output search also places its bar there. Every change of these calls this, so the
    /// layout is decided here.
    /// </summary>
    private void ApplyLayout()
    {
        bool edit = IsEditMode;
        bool topSearch = _searchBar.Visible && !ReferenceEquals(_searchPane, _output);
        int rowsBelow = _searchBar.Visible && !topSearch ? 3 : 2;
        _searchBar.Y = topSearch ? 1 : Pos.AnchorEnd(3);
        _list.Y = topSearch ? 2 : 1;
        _details.Y = topSearch ? 2 : 1;
        bool top = !_maximized;

        _listHeader.Visible = top;
        _list.Visible = top;
        _divider.Visible = top;
        _detailsHeader.Visible = top;
        _details.Visible = top;
        // The list and details share their first row and end at the bottom of the divider.
        _list.Height = edit ? Dim.Fill(rowsBelow) : Dim.Func(view => TopRowHeight(view) - (topSearch ? 2 : 1), _window);
        _details.Height = edit ? Dim.Fill(rowsBelow) : Dim.Func(view => TopRowHeight(view) - (topSearch ? 2 : 1), _window);
        _divider.Height = edit ? Dim.Fill(rowsBelow) : Dim.Func(TopRowHeight, _window);

        _outputHeader.Visible = !edit;
        _output.Visible = !edit;

        // The header moves when the top row is hidden; the output sits one row below it in both layouts.
        _outputHeader.Y = _maximized ? 0 : Pos.Bottom(_list);
        _output.Height = Dim.Fill(rowsBelow);
        _outputHeader.SetNeedsDraw();

        _window.SetNeedsLayout();
    }

    /// <summary>
    /// The column where the divider meets the output header, in the window's coordinates, or null when there is no divider (edit mode, or the
    /// output maximized). Read at each draw of the header (see <see cref="PaneHeader"/>).
    /// </summary>
    private int? JunctionColumn() => _divider.Visible ? _divider.Frame.X : null;

    /// <summary>
    /// Alt+E. In run mode, switches to edit mode unless environment scripts are running for a start or <see cref="Session.SwitchToEdit"/>
    /// refuses (the refusal is shown and nothing changes). Entering edit mode clears the marks, restores the output when it was maximized, and moves the focus off the output
    /// pane, which is hidden there, to the list. The open search follows the focus to the list. In edit mode, switches to run mode and
    /// keeps the focus where it is. Either way the layout, the status and the hints follow the mode.
    /// </summary>
    private void SwitchMode()
    {
        if (IsEditMode)
        {
            _session.SwitchToRun();
        }
        else
        {
            // A start still running its environment scripts (or listing its input values) keeps the session in run mode: its completion starts the commands.
            if (PreparingBlockerReason() is { } preparingReason)
            {
                ShowMessage("Cannot switch to edit mode: " + preparingReason);
                return;
            }

            string? refusal = _session.SwitchToEdit();
            if (refusal is not null)
            {
                ShowMessage(refusal);
                return;
            }

            _selection.Clear();
            _maximized = false;
            if (_output.HasFocus)
            {
                _list.SetFocus();
            }

            if (_searchPane is { } pane && !ReferenceEquals(pane, _list) && !ReferenceEquals(pane, _details))
            {
                RetargetSearch(_list);
            }
        }

        _list.SetNeedsDraw();
        _details.SetNeedsDraw();
        ApplyLayout();
        RefreshHints();
    }

    /// <summary>
    /// F4: edits a file in cfgedit, inside cmdr. The file is the focused base file's row (that base file), otherwise the opened file. Refused,
    /// with a message and nothing else, when the file does not exist yet, or when a command is running or has leftover processes, a sequence
    /// runs, a restart is pending, or environment scripts run before a start: the reload replaces the model. Unsaved changes are asked about
    /// first (Save saves them and goes on; Cancel and a cancelled question stop here). The editor opens in place of this window, and the
    /// controller calls <see cref="FinishEdit"/> when it has gone. Nothing happens without an editor (see the constructor).
    /// </summary>
    private void EditInCfgedit()
    {
        if (_editFile is null)
        {
            return;
        }

        string target = FocusedRow is FileRow { Source.IsBase: true } baseRow ? baseRow.Source.Path : _session.ConfigPath;
        if (!File.Exists(target))
        {
            ShowMessage($"{Path.GetFileName(target)} does not exist yet; save it first (Ctrl+S).");
            return;
        }

        string? blocker = PreparingBlockerReason() ?? _session.ReplaceBlocker();
        if (blocker is not null)
        {
            ShowMessage("Cannot edit the file: " + blocker);
            return;
        }

        // The reload would discard unsaved changes in either mode, so they are asked about in either mode.
        if (!_session.IsDirty)
        {
            OpenInCfgedit(target);
            return;
        }

        _dialogs.ChooseIn("Edit file", "Save changes before editing the file?", ["Save", "Cancel"], choice =>
        {
            // Nothing is saved or opened after a cancelled question, or once the window is closed (its tab was closed meanwhile).
            if (choice != 0 || _closed)
            {
                return;
            }

            // The question may have been open for a while: the file is checked again before it is saved and opened.
            string? stillBlocked = PreparingBlockerReason() ?? _session.ReplaceBlocker();
            if (stillBlocked is not null)
            {
                ShowMessage("Cannot edit the file: " + stillBlocked);
                return;
            }

            if (Save())
            {
                OpenInCfgedit(target);
            }
        });
    }

    // Opens the file in cfgedit, after the unsaved changes are settled. The editor's own failure is shown.
    private void OpenInCfgedit(string target)
    {
        string label = FocusedRow is FileRow { Source.IsBase: true } baseFile ? baseFile.Source.DisplayPath : Path.GetFileName(_session.ConfigPath);
        try
        {
            _editFile!(target, EditOptions(_check, label), FinishEdit);
        }
        catch (CfgeditException ex)
        {
            _dialogs.ShowError("Edit file", ex.Message);
        }
    }

    // The editor of the file has gone, and saved or not (see EditInCfgedit). A save loads the opened file again: a load that fails shows its error and
    // keeps the window and the session; one that loads stops this window, with the new session as Successor. A callback that arrives after the
    // controller was disposed does nothing.
    private void FinishEdit(bool saved)
    {
        if (_closed || !saved)
        {
            return;
        }

        Session reloaded;
        try
        {
            reloaded = Session.Load(_session.ConfigPath, _session.Mode);
        }
        catch (ConfigException ex)
        {
            _dialogs.ShowError("Configuration", ex.Message);
            return;
        }

        Successor = reloaded;
        SuccessorSelection = RowPath.Of(FocusedRow);
        _done();
    }

    /// <summary>True in edit mode: groups and commands can be changed, and nothing can be started (see <see cref="SwitchMode"/>).</summary>
    private bool IsEditMode => _session.Mode == SessionMode.Edit;

    /// <summary>
    /// Keys of the command list. Returns true when handled. Esc is always handled, so it never quits, and it does nothing else.
    /// </summary>
    /// <remarks>
    /// In run mode, Enter, Ctrl+C, Ctrl+R, Ctrl+L and Del act on the marks or the focused row here (Del clears their output). In edit mode
    /// Enter and F2 edit the focused row, Del deletes it, and Ctrl+N, Ctrl+G and Alt+Up/Down add and move. The info and output
    /// panes take the same keys for the shown command alone (<see cref="OnShownCommandKey"/>). Marking, moving, adding and
    /// collapsing are list-only. A file row does nothing with the command keys (see <see cref="IsIgnoredOnFile"/>); Ctrl+N and Ctrl+G
    /// add a command or a group as they do with no row focused.
    /// </remarks>
    public bool OnListKey(Key key)
    {
        if (OnGlobalKey(key))
        {
            return true;
        }

        ListRow? focused = FocusedRow;

        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            CycleFocusPane(backward: key == Key.Tab.WithShift);
            return true;
        }

        // Enter and F2 on a file row edit the opened file's top-level settings in edit mode, and do nothing in run mode.
        if (focused is FileRow file && (key == Key.Enter || key == Key.F2))
        {
            if (IsEditMode)
            {
                EditFile(file.Source);
            }

            return true;
        }

        // A file row takes the keys of a group or command row and does nothing with them: no action and no message.
        if (focused is FileRow && IsIgnoredOnFile(key))
        {
            return true;
        }

        // Marks are for run mode. In edit mode their keys are consumed and do nothing, so the list's own keys do not get them either.
        if (IsEditMode && IsMarkKey(key))
        {
            return true;
        }

        if (key == Key.Space)
        {
            if (focused is CommandRow command)
            {
                _selection.Toggle(command.Entry);
                _list.SetNeedsDraw();
            }

            return true;
        }

        if (key == Key.CursorLeft || IsPlain(key, 'h'))
        {
            CollapseOrFocusHeader(focused);
            return true;
        }

        if (key == Key.CursorRight || IsPlain(key, 'l'))
        {
            ExpandHeader(focused);
            return true;
        }

        if (IsPlain(key, 'z'))
        {
            ToggleFold(focused);
            return true;
        }

        if (key == Key.D0.WithAlt)
        {
            ToggleAllFolds();
            return true;
        }

        if (key == Key.CursorUp.WithShift)
        {
            return ExtendMarks(-1);
        }

        if (key == Key.CursorDown.WithShift)
        {
            return ExtendMarks(1);
        }

        if (key == Key.A.WithCtrl)
        {
            if (focused is not null)
            {
                _selection.ToggleAll(GroupOf(focused));
                _list.SetNeedsDraw();
            }

            return true;
        }

        if (key == Key.C)
        {
            CopyCommandLine(focused);
            return true;
        }

        // The edit keys act in edit mode and say how to get there in run mode.
        if (key == Key.N.WithCtrl)
        {
            return EditOnly(() => AddCommand(focused));
        }

        if (key == Key.G.WithCtrl)
        {
            return EditOnly(() => AddGroup(focused));
        }

        if (key == Key.F2)
        {
            return EditOnly(() => EditFocused(focused));
        }

        if (key == Key.Delete)
        {
            if (IsEditMode)
            {
                DeleteFocused(focused);
            }
            else
            {
                ClearOutputs(TargetOf(focused));
            }

            return true;
        }

        if (key == Key.CursorUp.WithAlt)
        {
            return EditOnly(() => MoveItem(focused, -1));
        }

        if (key == Key.CursorDown.WithAlt)
        {
            return EditOnly(() => MoveItem(focused, 1));
        }

        if (key == Key.Enter)
        {
            if (IsEditMode)
            {
                EditFocused(focused);
            }
            else
            {
                Activate(TargetOf(focused));
            }

            return true;
        }

        // Esc closes the search when it is open, and is consumed either way so that it never quits the application. Stopping is Ctrl+C only.
        if (key == Key.Esc)
        {
            return OnPaneEscape();
        }

        // The run keys act in run mode and say how to get there in edit mode.
        if (key == Key.C.WithCtrl)
        {
            return RunOnly(() => StopTargets(TargetOf(focused)));
        }

        if (key == Key.R.WithCtrl)
        {
            return RunOnly(() => RestartTargets(TargetOf(focused)));
        }

        if (IsLogKey(key))
        {
            return RunOnly(() => ToggleLog(focused));
        }

        if (key == Key.F5)
        {
            return RunOnly(() => RerunEnvScripts(focused));
        }

        return false;
    }

    /// <summary>Space, Shift+Up and Shift+Down (extend the marks) and Ctrl+A (mark all in the group). Ctrl+click is a mouse action, see <see cref="OnCtrlClick"/>.</summary>
    private static bool IsMarkKey(Key key) =>
        key == Key.Space || key == Key.CursorUp.WithShift || key == Key.CursorDown.WithShift || key == Key.A.WithCtrl;

    /// <summary>
    /// Runs the environment scripts of the focused group or command again at the next start (F5): they are forgotten, so the next
    /// start runs them again. Says whether any script applies. Does nothing without a group or command row.
    /// </summary>
    private void RerunEnvScripts(ListRow? row)
    {
        ItemEntry? item = row switch
        {
            GroupRow group => group.Group,
            CommandRow command => command.Entry,
            _ => null,
        };
        if (item is null)
        {
            return;
        }

        bool any = _session.EnvScriptOwnersOf(item).Count > 0;
        _session.RefreshEnvScripts(item);
        ShowMessage(any ? "Environment scripts will run again at the next start" : "No environment scripts apply here");
    }

    /// <summary>
    /// The keys a file row takes and does nothing with: Del, Space, Ctrl+A, Ctrl+C, c, Ctrl+R, Ctrl+L, F5 and Alt+Up/Down. Enter and F2 are not
    /// among them (in edit mode they edit the opened file's settings, see <see cref="OnListKey"/>), and Ctrl+N and Ctrl+G are not among
    /// them either: they add a command or a group whatever row is focused. Left, Right, Up, Down and Shift+Up/Down are not among them.
    /// </summary>
    private static bool IsIgnoredOnFile(Key key) =>
        key == Key.Delete || key == Key.Space || key == Key.A.WithCtrl || key == Key.C
        || key == Key.C.WithCtrl || key == Key.R.WithCtrl || key == Key.CursorUp.WithAlt || key == Key.CursorDown.WithAlt || IsLogKey(key)
        || key == Key.F5;

    /// <summary>
    /// Runs an edit-mode action in edit mode. In run mode it shows the message that says how to reach edit mode. Always handled.
    /// </summary>
    private bool EditOnly(Action action)
    {
        if (IsEditMode)
        {
            action();
        }
        else
        {
            ShowMessage(EditOnlyMessage);
        }

        return true;
    }

    /// <summary>
    /// Runs a run-mode action in run mode. In edit mode it shows the message that says how to reach run mode. Always handled.
    /// </summary>
    private bool RunOnly(Action action)
    {
        if (IsEditMode)
        {
            ShowMessage(RunOnlyMessage);
        }
        else
        {
            action();
        }

        return true;
    }

    /// <summary>
    /// The command keys of the info and output panes: Enter starts (edits in edit mode), Ctrl+C stops, Ctrl+R restarts, Ctrl+L toggles the
    /// log, F5 runs its environment scripts again at the next start, F2 edits, and Del deletes in edit mode or clears the output in
    /// run mode. They act on the command the panes show (the
    /// focused row, when it is a command) and on that command alone: marks are ignored. A group header shows no command, so these
    /// keys do nothing there. Returns true for these keys, even when nothing is done; the panes handle their own keys first and
    /// call this for the rest.
    /// </summary>
    public bool OnShownCommandKey(Key key)
    {
        if (key == Key.Enter)
        {
            if (IsEditMode)
            {
                EditFocused(ShownRow);
            }
            else
            {
                Activate(ShownTarget());
            }

            return true;
        }

        if (key == Key.C.WithCtrl)
        {
            return RunOnly(() => StopTargets(ShownTarget()));
        }

        if (key == Key.R.WithCtrl)
        {
            return RunOnly(() => RestartTargets(ShownTarget()));
        }

        if (IsLogKey(key))
        {
            return RunOnly(() => ToggleLog(ShownRow));
        }

        if (key == Key.F5)
        {
            return RunOnly(() => RerunEnvScripts(ShownRow));
        }

        if (key == Key.F2)
        {
            return EditOnly(() => EditFocused(ShownRow));
        }

        if (key == Key.Delete)
        {
            if (IsEditMode)
            {
                DeleteFocused(ShownRow);
            }
            else
            {
                ClearOutputs(ShownTarget());
            }

            return true;
        }

        return false;
    }

    /// <summary>The focused row when it is a command, which is the command the info and output panes show; otherwise null.</summary>
    private ListRow? ShownRow => FocusedRow as CommandRow;

    /// <summary>The target of a key in the info or output pane: the shown command alone, or null when a group header is focused.</summary>
    private ActionTarget? ShownTarget() => ShownRow is CommandRow command ? new CommandsTarget(new[] { command.Entry }) : null;

    /// <summary>Ctrl+L. Both the list and the panes turn the log on or off with it.</summary>
    private static bool IsLogKey(Key key) => key == Key.L.WithCtrl;

    /// <summary>
    /// The letter <paramref name="ch"/> typed without Ctrl or Alt, shifted or not: 'j' and 'J' are different characters, so the
    /// case of <paramref name="ch"/> decides which one matches. Vim-style movement and the fold keys use it, as cfgedit does.
    /// </summary>
    internal static bool IsPlain(Key key, char ch) => !key.IsCtrl && !key.IsAlt && key.AsRune.Value == ch;

    /// <summary>
    /// Tab moves the focus through the list, the details strip and the output, and Shift+Tab backward. Handled here rather
    /// than by Terminal.Gui's focus traversal, which did not move focus between these views in this setup. In edit mode the
    /// output is hidden, so the focus moves between the list and the details strip only.
    /// </summary>
    public void CycleFocusPane(bool backward)
    {
        // While the output is maximized, the other panes are hidden and must not get the focus.
        View[] panes = IsEditMode ? new View[] { _list, _details }
            : _maximized ? new View[] { _output }
            : new View[] { _list, _details, _output };
        panes[FocusCycle.Next(Array.FindIndex(panes, pane => pane.HasFocus), panes.Length, backward)].SetFocus();
    }

    /// <summary>Called by the details view after its scroll position changed. Updates the range shown in its title.</summary>
    public void OnDetailsScrolled() => UpdateDetailsTitle();

    /// <summary>
    /// Ctrl+click toggles the mark of the row clicked (an index into the shown rows). Without a row, the focused row is used.
    /// Group headers have no mark. Marks are for run mode: in edit mode the click does nothing.
    /// </summary>
    public void OnCtrlClick(int rowIndex)
    {
        if (IsEditMode)
        {
            return;
        }

        int index = rowIndex >= 0 ? rowIndex : FocusedIndex;
        if (index >= 0 && index < _rows.Count && _rows[index] is CommandRow command)
        {
            _selection.Toggle(command.Entry);
            _list.SetNeedsDraw();
        }
    }

    /// <summary>
    /// A plain click on the ▾ or ▸ of a file row or a group header (see <see cref="RowLayout.GroupGlyphColumn"/>). Focuses the header and
    /// toggles it the way the keys do: Left collapses an expanded header and Right expands a collapsed one. Command rows are left alone.
    /// </summary>
    public void OnGroupGlyphClick(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _rows.Count || _rows[rowIndex] is CommandRow)
        {
            return;
        }

        ListRow header = _rows[rowIndex];
        FocusRowIndex(rowIndex);
        if (_collapsed.Contains(TreeRows.KeyOf(header)))
        {
            ExpandHeader(header);
        }
        else
        {
            CollapseOrFocusHeader(header);
        }
    }

    /// <summary>Index into the shown rows of the focused row, or -1 when nothing is focused.</summary>
    private int FocusedIndex => _list.SelectedItem is { } line ? _source.Lines.LineToRow(line) : -1;

    private ListRow? FocusedRow
    {
        get
        {
            int i = FocusedIndex;
            return i >= 0 && i < _rows.Count ? _rows[i] : null;
        }
    }

    /// <summary>Focuses the shown row at the index (its main line) and reveals it. -1 clears the focus.</summary>
    private void FocusRowIndex(int rowIndex)
    {
        int line = _source.Lines.RowToLine(rowIndex);
        _list.SelectedItem = line >= 0 ? line : null;
        _list.RevealFocusedBlock();
    }

    private int IndexOfKey(object? key)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (ReferenceEquals(KeyOf(_rows[i]), key))
            {
                return i;
            }
        }

        return -1;
    }

    private ActionTarget? TargetOf(ListRow? focused) => focused is null ? null : _selection.Targets(focused);

    /// <summary>The commands an action applies to: every command below a group, or the commands of the target.</summary>
    private static IReadOnlyList<CommandEntry> CommandsOf(ActionTarget target) => target switch
    {
        GroupTarget group => group.Group.AllCommands,
        CommandsTarget commands => commands.Commands,
        _ => Array.Empty<CommandEntry>(),
    };

    private static GroupEntry GroupOf(ListRow row) => row switch
    {
        GroupRow group => group.Group,
        CommandRow command => command.Entry.Group,
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Unknown row type."),
    };

    private static object? KeyOf(ListRow? row) => row is null ? null : TreeRows.KeyOf(row);

    private static bool IsStoppable(CommandEntry entry)
    {
        if (entry.IsQueued)
        {
            return true;
        }

        ProcessState state = entry.Process.Snapshot.State;
        return state is ProcessState.Running or ProcessState.Stopping;
    }

    private void OnEntryChanged(CommandEntry entry)
    {
        if (_closed || Interlocked.Exchange(ref _refreshPending, 1) == 1)
        {
            return;
        }

        Invoke(() =>
        {
            Volatile.Write(ref _refreshPending, 0);
            RedrawLists();
        });
    }

    private void OnStructureChanged()
    {
        if (_closed)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId == _uiThreadId)
        {
            RebuildRows();
        }
        else
        {
            Invoke(RebuildRows);
        }
    }

    private void Invoke(Action action)
    {
        try
        {
            _app.Invoke(action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The application has stopped; there is nothing left to update.
        }
    }

    // The ticks keep being scheduled while the controller is hidden (see Deactivate): they return at once, and the first one after Activate
    // shows the load errors.
    private bool OnFastTick()
    {
        if (_closed)
        {
            return false;
        }

        if (!_active)
        {
            return true;
        }

        if (!_loadErrorsShown)
        {
            // Shown once, after the first frame, so that the message box has a screen behind it.
            _loadErrorsShown = true;
            if (_session.LoadErrors.Count > 0)
            {
                string text = "The configuration has errors:\n" + string.Join("\n", _session.LoadErrors)
                    + "\n\nFix them here or in the file; Ctrl+S reports them again.";
                Confirm.Error(_app, _window, "Configuration", text);
            }
        }

        RefreshFastState();
        return true;
    }

    /// <summary>
    /// What the fast tick refreshes: the focused views when the focus moved, the output and the titles, the search, the hints, and the expiry of
    /// a message. <see cref="Activate"/> runs it at once, so that a hidden controller shows the right state when it is shown.
    /// </summary>
    private void RefreshFastState()
    {
        object? key = KeyOf(FocusedRow);
        if (!ReferenceEquals(key, _shownKey))
        {
            UpdateFocusedViews();
        }

        _output.Tick();
        UpdateOutputTitle();
        UpdateDetailsTitle();
        TickSearch();

        // The Enter hint depends on the targets, their states and marks; it is recomputed on every tick.
        ShowHints();

        if (_message is not null && DateTimeOffset.UtcNow >= _messageUntil)
        {
            ClearMessage();
        }
    }

    private bool OnSlowTick()
    {
        if (_closed)
        {
            return false;
        }

        if (!_active)
        {
            return true;
        }

        // Only a running, starting or stopping command shows a duration that grows with the clock. Every other change arrives as
        // an event (OnEntryChanged), so with nothing like that in view the tick draws nothing: a redraw of one view redraws the
        // whole window in Terminal.Gui, and that once a second was most of cmdr's own idle CPU.
        if (ShowsElapsedTime(_rows))
        {
            _list.SetNeedsDraw();
        }

        return true;
    }

    /// <summary>True if one of the visible rows is a command whose status shows an elapsed time.</summary>
    internal static bool ShowsElapsedTime(IReadOnlyList<ListRow> rows)
    {
        foreach (ListRow row in rows)
        {
            if (row is CommandRow { Entry.Process.Snapshot.State: ProcessState.Running or ProcessState.Stopping })
            {
                return true;
            }
        }

        return false;
    }

    private void RedrawLists()
    {
        _list.SetNeedsDraw();
        _details.SetNeedsDraw();
    }

    private void RebuildRows()
    {
        ListRow? focusedRow = FocusedRow;
        object? focusKey = KeyOf(focusedRow);
        int previousIndex = Math.Max(FocusedIndex, 0);

        // Collapsed state of removed groups is dropped; a focused row that is now hidden gives the focus to the header that hides it.
        _collapsed.RemoveWhere(key => key is GroupEntry group && !_session.AllGroups.Any(existing => ReferenceEquals(existing, group)));
        if (focusedRow is GroupRow or CommandRow && TreeRows.FocusHeaderFor(TreeRows.ItemOf(focusedRow), _collapsed) is { } header)
        {
            focusKey = header;
        }

        _rows = VisibleRows(_session.BuildRows());
        _source.Rows = _rows;
        _selection.Prune();
        // The top row's height is a function of the list's line count; the function is evaluated at layout.
        _window.SetNeedsLayout();

        int index = focusKey is null ? -1 : IndexOfKey(focusKey);
        if (index < 0 && _rows.Count > 0)
        {
            // Nothing had the focus (the first load): the first group or command, so that a file row does not take it. With no
            // group or command at all, the first file row.
            index = focusedRow is null ? FirstItemRowIndex() : Math.Clamp(previousIndex, 0, _rows.Count - 1);
        }

        FocusRowIndex(index);
        UpdateFocusedViews();
    }

    /// <summary>
    /// The height of the top row (the header of each pane and the list's display lines), at most 60% of the window's height, and at least
    /// <see cref="TopRowMinHeight"/>. The minimum wins when the window is shorter than that. <paramref name="window"/> is the window.
    /// </summary>
    private int TopRowHeight(View? window)
    {
        int height = window?.Viewport.Height ?? 0;
        int wanted = _source.Count + 1;
        return Math.Max(TopRowMinHeight, Math.Min(height * TopRowMaxPercent / 100, wanted));
    }

    /// <summary>The width of the list: 40% of the window's width, and at least 32 columns. <paramref name="window"/> is the window.</summary>
    private static int ListWidth(View? window) => Math.Max(32, (window?.Viewport.Width ?? 0) * 40 / 100);

    /// <summary>The rows shown: everything below a collapsed file or group is left out, at any depth.</summary>
    private IReadOnlyList<ListRow> VisibleRows(IReadOnlyList<ListRow> all) => TreeRows.Visible(all, _collapsed);

    /// <summary>
    /// The index of the first row that is not a file row (the first group or command), or of the first row when there is none. Used
    /// for the focus when nothing had it.
    /// </summary>
    private int FirstItemRowIndex()
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            if (_rows[i] is not FileRow)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>Points the details and output views at the focused row. Called when the focus moves or the rows change.</summary>
    private void UpdateFocusedViews()
    {
        ListRow? row = FocusedRow;
        _shownKey = KeyOf(row);

        _details.Show(row, DetailsText.ConfigDirFor(row, _session.ConfigDir));
        _output.Show((row as CommandRow)?.Entry);
        UpdateOutputTitle();
        UpdateDetailsTitle();
        _list.SetNeedsDraw();
    }

    /// <summary>The details title: the path of the focused row, with the range shown when its content overflows.</summary>
    private void UpdateDetailsTitle()
    {
        string title = DetailsText.TitleWithRange(DetailsText.Title(FocusedRow), _details.Scroll);
        if (title != _detailsTitle)
        {
            _detailsTitle = title;
            _detailsHeader.HeaderTitle = title;
        }
    }

    private void UpdateOutputTitle()
    {
        string title;
        if (FocusedRow is not CommandRow)
        {
            title = "Output";
        }
        else
        {
            title = _output.Following ? "Output — following —" : "Output — paused (End to follow) —";
        }

        if (title != _outputTitle)
        {
            _outputTitle = title;
            _outputHeader.HeaderTitle = title;
        }
    }

    /// <summary>Called by the output view when its focus changes. The header shows the focus state in its title.</summary>
    public void OnOutputFocusChanged(bool hasFocus)
    {
        if (_outputHeader is null)
        {
            return;
        }

        _outputHeader.PaneFocused = hasFocus;
    }

    /// <summary>
    /// Left: on a command, collapses its group (the focus moves to the header). On an expanded header, collapses it. On a collapsed
    /// group, moves the focus to the header of its parent, or to its file row at top level. A file row collapses; a collapsed file
    /// does nothing, as there is no header above a file.
    /// </summary>
    private void CollapseOrFocusHeader(ListRow? focused)
    {
        switch (focused)
        {
            case FileRow file when _collapsed.Contains(file.Source):
                break;

            case FileRow file:
                _collapsed.Add(file.Source);
                RebuildRows();
                break;

            case GroupRow group when _collapsed.Contains(group.Group):
                object owner = group.Group.Parent is { } parent ? parent : group.Group.Source;
                FocusKey(owner);
                break;

            case GroupRow group:
                _collapsed.Add(group.Group);
                RebuildRows();
                break;

            case CommandRow command:
                // RebuildRows moves the focus of a command in a collapsed group to its header.
                _collapsed.Add(command.Entry.Group);
                RebuildRows();
                break;
        }
    }

    /// <summary>Right: expands a collapsed file or group header; the focus stays on it. Otherwise nothing.</summary>
    private void ExpandHeader(ListRow? focused)
    {
        object? key = focused switch
        {
            FileRow file => file.Source,
            GroupRow group => group.Group,
            _ => null,
        };
        if (key is not null && _collapsed.Remove(key))
        {
            RebuildRows();
        }
    }

    /// <summary>
    /// z: folds or unfolds the header of the focused row, as Left and Right do. A command row folds its group, which is what Left does
    /// on it. Nothing without a row.
    /// </summary>
    private void ToggleFold(ListRow? focused)
    {
        object? key = focused switch
        {
            CommandRow command => command.Entry.Group,
            null => null,
            _ => TreeRows.KeyOf(focused),
        };
        if (key is null)
        {
            return;
        }

        if (_collapsed.Remove(key))
        {
            RebuildRows();
        }
        else
        {
            CollapseOrFocusHeader(focused);
        }
    }

    /// <summary>
    /// Alt+0: collapses every group when any of them is expanded; otherwise expands them all. File rows keep their state: collapsing
    /// a file would hide all its groups. The focus moves to a header when its rows are hidden (see <see cref="RebuildRows"/>).
    /// </summary>
    private void ToggleAllFolds()
    {
        List<object> headers = _session.AllGroups.Cast<object>().ToList();
        if (headers.Any(header => !_collapsed.Contains(header)))
        {
            _collapsed.UnionWith(headers);
        }
        else
        {
            _collapsed.ExceptWith(headers);
        }

        RebuildRows();
    }

    /// <summary>The search of the command list. Valid after <see cref="Build"/>.</summary>
    internal ISearchTarget ListSearch => _listSearch;

    /// <summary>
    /// Collapses again the files and groups that the list search expanded, except those that hold the focused row, and forgets them.
    /// Those the user collapsed or expanded in the meantime need nothing: collapsing a collapsed one changes nothing.
    /// </summary>
    internal void RestoreSearchCollapsed()
    {
        ListRow? focused = FocusedRow;
        bool changed = false;
        foreach (object key in _searchExpanded)
        {
            bool exists = key is ConfigSource || _session.AllGroups.Any(existing => ReferenceEquals(existing, key));
            if (!HoldsFocus(key, focused) && exists)
            {
                changed |= _collapsed.Add(key);
            }
        }

        _searchExpanded.Clear();
        if (changed)
        {
            RebuildRows();
        }
    }

    /// <summary>
    /// Whether the focused row is in the file or group with the key: the file row itself, or an item of that file, or a group or command
    /// below that group.
    /// </summary>
    private static bool HoldsFocus(object key, ListRow? focused)
    {
        if (focused is null)
        {
            return false;
        }

        if (focused is FileRow focusedFile)
        {
            return ReferenceEquals(focusedFile.Source, key);
        }

        ItemEntry item = TreeRows.ItemOf(focused);
        if (key is ConfigSource file)
        {
            return ReferenceEquals(item.Source, file);
        }

        return item.Parent is { } parent && GroupTree.IsSelfOrDescendant(parent, (GroupEntry)key);
    }

    #region Search

    // The search bar searches the pane that had the focus when it opened (the target). Only that pane highlights. While the bar
    // is open, the focus moving to another pane moves the search there (see RetargetSearch). Keys go to the bar while its field
    // has the focus; the bar reports them through its events.

    /// <summary>
    /// Esc in a pane: cancels the input listings in progress (their start is cancelled, see <see cref="CompletePreparation"/>), and closes
    /// the search when it is open, without clearing its text. Returns true: Esc is always handled.
    /// </summary>
    public bool OnPaneEscape()
    {
        CancelListings();
        CloseSearch();
        return true;
    }

    /// <summary>
    /// '/' or Ctrl+F. Closed: opens the bar over the focused pane with the last query, the text selected, and the focus in the field.
    /// Open: focuses the field with its text selected, and moves the search to the focused pane first when another pane has the focus.
    /// When the info or output pane has a selection within one line (see <see cref="SelectionSeedOf"/>), the query is the selected text
    /// instead, with the options of the last query (closed) or of the bar (open), and the selected occurrence is the first match. A
    /// selection that spans lines leaves the query as it was.
    /// </summary>
    private void OpenSearch()
    {
        View pane = FocusedPane() ?? _list;
        SearchSeed? seed = SelectionSeedOf(pane);
        if (_searchPane is not null)
        {
            if (!ReferenceEquals(pane, _searchPane))
            {
                RetargetSearch(pane);
            }

            if (seed is { } open)
            {
                SearchQuery query = SeedQuery(_searchBar.Query, open.Text);
                _lastQuery = query;
                _searchBar.SetQuery(query);
                ApplySearch(query, find: true, open);
            }

            _searchBar.FocusField(selectAll: true);
            return;
        }

        _searchPane = pane;
        SetSearchBarOpen(true);
        SearchQuery start = seed is { } closed ? SeedQuery(_lastQuery, closed.Text) : _lastQuery;
        if (seed is not null)
        {
            _lastQuery = start;
        }

        _searchBar.SetQuery(start);
        _searchBar.FocusField(selectAll: true);
        ApplySearch(start, find: true, seed);
    }

    /// <summary>
    /// The query a selection seeds: the options of <paramref name="options"/> and the selected text as the pattern, escaped when the
    /// Regex option is on so that it matches itself.
    /// </summary>
    private static SearchQuery SeedQuery(SearchQuery options, string text) =>
        options with { Text = options.Regex ? System.Text.RegularExpressions.Regex.Escape(text) : text };

    /// <summary>
    /// The selection seed of a pane (see <c>SelectionSeed</c> on the info and output panes): null for the list, which has no
    /// selection, and for a pane with no seed.
    /// </summary>
    private SearchSeed? SelectionSeedOf(View pane)
    {
        if (ReferenceEquals(pane, _details))
        {
            return _details.SelectionSeed();
        }

        return ReferenceEquals(pane, _output) ? _output.SelectionSeed() : null;
    }

    /// <summary>Makes the seed the active match of the info or output pane (see <c>ActivateSeed</c>). The list has no seed.</summary>
    private void ActivateSeed(View pane, SearchSeed seed)
    {
        if (ReferenceEquals(pane, _details))
        {
            _details.ActivateSeed(seed);
        }
        else if (ReferenceEquals(pane, _output))
        {
            _output.ActivateSeed(seed);
        }
    }

    /// <summary>
    /// F3 (backward false) and Shift+F3 (backward true) with the bar closed. With a previous query, reopens the bar over the focused
    /// pane with that query and moves to the next match, keeping the focus in the pane. Without one, opens the bar as '/' does.
    /// </summary>
    private bool OnFindKey(bool backward)
    {
        if (_searchPane is not null)
        {
            FindNext(backward);
            return true;
        }

        if (_lastQuery.Text.Length == 0)
        {
            OpenSearch();
            return true;
        }

        _searchPane = FocusedPane() ?? _list;
        SetSearchBarOpen(true);
        _searchBar.SetQuery(_lastQuery);
        ApplySearch(_lastQuery, find: false);
        FindNext(backward);
        return true;
    }

    /// <summary>
    /// Applies the query to the target. With a <paramref name="seed"/>, the selected occurrence becomes the active match before the
    /// find, so the find starts there. With <paramref name="find"/>, moves to the first match from the origin, as typing does.
    /// </summary>
    private void ApplySearch(SearchQuery query, bool find, SearchSeed? seed = null)
    {
        _searchPattern = SearchPattern.Create(query, out _);
        View pane = _searchPane!;
        ISearchTarget target = SearchTargetFor(pane);
        target.SetSearch(_searchPattern);
        if (seed is { } selected && _searchPattern is not null)
        {
            ActivateSeed(pane, selected);
        }

        if (_searchPattern is not null && find)
        {
            target.Find(backward: false, inclusive: true);
        }

        RefreshSearchStatus();
    }

    /// <summary>
    /// The bar's query changed by the user: applies it and moves to the first match from the origin. A non-empty query becomes
    /// <see cref="_lastQuery"/> at once, so that clearing the field does not lose it for F3 and '/' after the bar closes.
    /// </summary>
    private void OnSearchQueryChanged(SearchQuery query)
    {
        if (query.Text.Length > 0)
        {
            _lastQuery = query;
        }

        if (_searchPane is not null)
        {
            ApplySearch(query, find: true);
        }
    }

    /// <summary>Moves the target to the next (or previous) match. Wrapping shows a message; no match shows in the bar's status.</summary>
    private void FindNext(bool backward)
    {
        if (_searchPane is null || _searchPattern is null)
        {
            return;
        }

        if (SearchTargetFor(_searchPane).Find(backward, inclusive: false) == SearchResult.Wrapped)
        {
            ShowMessage("Search wrapped");
        }

        RefreshSearchStatus();
    }

    /// <summary>
    /// Moves the search to <paramref name="pane"/>: the old target drops its highlights, and the new one takes the current pattern
    /// without moving to a match, so that it does not jump.
    /// </summary>
    private void RetargetSearch(View pane)
    {
        SearchTargetFor(_searchPane!).SetSearch(null);
        _searchPane = pane;
        SearchTargetFor(pane).SetSearch(_searchPattern);
        ApplyLayout();
        RefreshSearchStatus();
    }

    /// <summary>
    /// Closes the search: remembers the text as a history term, keeps the last non-empty query for F3 and '/' (with the bar's current
    /// options, even when the field was cleared), clears the target's highlights, collapses the groups the search expanded, and hides the bar.
    /// </summary>
    private void CloseSearch()
    {
        if (_searchPane is not { } pane)
        {
            return;
        }

        _searchBar.RememberQuery();
        SearchQuery query = _searchBar.Query;
        // An empty field keeps the last non-empty text, so that F3 after a clear and a close brings it back.
        _lastQuery = query.Text.Length > 0
            ? query
            : _lastQuery with { CaseSensitive = query.CaseSensitive, WholeWord = query.WholeWord, Regex = query.Regex };
        SearchTargetFor(pane).SetSearch(null);
        _searchPattern = null;
        if (_searchBar.HasFieldFocus)
        {
            pane.SetFocus();
        }

        _searchPane = null;
        RestoreSearchCollapsed();
        SetSearchBarOpen(false);
    }

    /// <summary>Shows or hides the bar. The panes above it are one row shorter while the bar is shown (see <see cref="ApplyLayout"/>).</summary>
    private void SetSearchBarOpen(bool open)
    {
        _searchBar.Visible = open;
        ApplyLayout();
    }

    /// <summary>Moves the focus from the bar back to the target pane; the bar stays open.</summary>
    private void FocusSearchPane() => _searchPane?.SetFocus();

    /// <summary>
    /// Shows the bar's status for the current query and target: empty, invalid, too slow (the pattern was abandoned after a timeout),
    /// no matches, "N of M", or "M matches".
    /// </summary>
    private void RefreshSearchStatus()
    {
        if (_searchPane is null)
        {
            return;
        }

        SearchQuery query = _searchBar.Query;
        if (query.Text.Length == 0)
        {
            _searchBar.SetStatus(string.Empty);
            return;
        }

        if (_searchPattern is null)
        {
            _searchBar.SetStatus("invalid pattern");
            return;
        }

        SearchStatus status = SearchTargetFor(_searchPane).SearchStatus();
        string text = _searchPattern.TimedOut ? "pattern too slow"
            : status.Count == 0
            ? "no matches"
            : status.Active > 0 ? $"{status.Active} of {status.Count}" : $"{status.Count} matches";
        _searchBar.SetStatus(text);
    }

    /// <summary>Every tick while the bar is open: moves the search to the focused pane when it is not the target, and refreshes the status.</summary>
    private void TickSearch()
    {
        if (_searchPane is null)
        {
            return;
        }

        if (FocusedPane() is { } pane && !ReferenceEquals(pane, _searchPane))
        {
            RetargetSearch(pane);
        }

        RefreshSearchStatus();
    }

    /// <summary>The pane that has the focus among the list, the info and the output panes, or null (the bar or nothing).</summary>
    private View? FocusedPane() =>
        _list.HasFocus ? _list
        : _details.HasFocus ? _details
        : _output.HasFocus ? _output
        : null;

    /// <summary>The search of a pane: the list's own search, or the pane itself.</summary>
    private ISearchTarget SearchTargetFor(View pane)
    {
        if (ReferenceEquals(pane, _list))
        {
            return _listSearch;
        }

        return ReferenceEquals(pane, _details) ? _details : _output;
    }

    #endregion Search

    /// <summary>Every row of the session, including those inside collapsed groups.</summary>
    IReadOnlyList<ListRow> IListSearchHost.AllRows => _session.BuildRows();

    /// <summary>The key of the focused row (see <see cref="TreeRows.KeyOf"/>), or null when no row is focused.</summary>
    object? IListSearchHost.FocusedKey => KeyOf(FocusedRow);

    /// <summary>
    /// Expands the collapsed file and groups above the item (its file, then its groups), remembering them for
    /// <see cref="RestoreSearchCollapsed"/>, then focuses the row. A file row is always shown, so it expands nothing.
    /// </summary>
    void IListSearchHost.Reveal(object key)
    {
        bool removed = false;
        if (key is ItemEntry item)
        {
            removed |= RevealCollapsed(item.Source);
            for (GroupEntry? ancestor = item.Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                removed |= RevealCollapsed(ancestor);
            }
        }

        if (removed)
        {
            RebuildRows();
            // The top row grows with the list; laid out first, the list reveals the item in its new height instead of scrolling
            // for the old one.
            _window.Layout();
        }

        FocusKey(key);
    }

    /// <summary>Expands a collapsed file or group for the search, remembering it for <see cref="RestoreSearchCollapsed"/>. True when it was collapsed.</summary>
    private bool RevealCollapsed(object key)
    {
        if (!_collapsed.Remove(key))
        {
            return false;
        }

        _searchExpanded.Add(key);
        return true;
    }

    /// <summary>Redraws the command list.</summary>
    void IListSearchHost.RedrawList() => _list.SetNeedsDraw();

    private bool ExtendMarks(int delta)
    {
        int from = FocusedIndex;
        int to = from + delta;
        if (from < 0 || to < 0 || to >= _rows.Count)
        {
            return true;
        }

        FocusRowIndex(to);
        UpdateFocusedViews();

        if (_rows[to] is not CommandRow target)
        {
            return true;
        }

        if (_selection.Group is { } marked && marked != target.Entry.Group)
        {
            // Another group: the marks move to the new row alone (Toggle switches the group).
            _selection.Toggle(target.Entry);
        }
        else if (_rows[from] is CommandRow previous && previous.Entry.Group == target.Entry.Group)
        {
            Mark(previous.Entry);
            Mark(target.Entry);
        }
        else
        {
            Mark(target.Entry);
        }

        _list.SetNeedsDraw();
        return true;
    }

    private void Mark(CommandEntry entry)
    {
        if (!_selection.IsMarked(entry))
        {
            _selection.Toggle(entry);
        }
    }

    /// <summary>
    /// Enter: starts the target, or force-kills what is stopping or left over. A null target does nothing. When the start needs environment
    /// scripts, they run in the background first (see <see cref="StartPreparation"/>) and the start follows their completion. Nothing new is
    /// prepared for commands whose scripts are already running.
    /// </summary>
    private void Activate(ActionTarget? target)
    {
        if (target is null || CommandsOf(target).Count == 0)
        {
            return;
        }

        if (AnyPreparing(CommandsOf(target)))
        {
            ShowMessage(AnyListing(CommandsOf(target)) ? AlreadyListingMessage : AlreadyPreparingMessage);
            return;
        }

        try
        {
            // Decided now, when Enter is pressed: the dialog below is modal and processes keep changing while it is open.
            PreparedActivation? prepared = target switch
            {
                GroupTarget group => _session.PrepareActivate(group.Group),
                CommandsTarget commands => _session.PrepareActivate(commands.Commands),
                _ => null,
            };
            if (prepared is null)
            {
                return;
            }

            // The input values are listed first when the inputs have choices; the dialog then follows the listing.
            WithInputChoices(prepared.Requests, prepared.Startable, choices => AskAndStart(target, prepared, choices));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>
    /// The input dialog of a start, then its environment scripts and the start. A cancelled dialog starts nothing. <paramref name="choices"/> are
    /// the listed values of the inputs (null when none were listed). The rest of the start runs in the dialog's callback (see
    /// <see cref="ContinueActivation"/>).
    /// </summary>
    private void AskAndStart(ActionTarget target, PreparedActivation prepared, IReadOnlyDictionary<string, InputChoicesOutcome>? choices)
    {
        if (prepared.Requests.Count == 0)
        {
            ContinueActivation(prepared, null);
            return;
        }

        try
        {
            InputDialog.Ask(_app, _window, TargetTitle(target), prepared.Requests, choices, inputs =>
            {
                if (inputs is not null)
                {
                    ContinueActivation(prepared, inputs);
                }
            });
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>
    /// Carries on a start with the input values (null when it needs none): its environment scripts, then the start. The decision was made
    /// when Enter was pressed; the start carries it out with the commands as they are now (see <c>Session.Activate</c>), so processes that
    /// changed while the dialog was open are handled there. Does nothing once the window is closed.
    /// </summary>
    private void ContinueActivation(PreparedActivation prepared, IReadOnlyDictionary<string, string>? inputs)
    {
        if (_closed)
        {
            return;
        }

        try
        {
            // A refused start runs no script (it only reports why), and a start that needs none is made at once, as before.
            if (!prepared.Refused && _session.NeedsEnvScripts(prepared.Startable))
            {
                StartPreparation(PreparationKind.Activation, prepared.Startable, inputs, values => ActivateWith(prepared, inputs, values));
                return;
            }

            ActivateWith(prepared, inputs, null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>
    /// Calls <paramref name="onReady"/> with the listed values of the inputs (see <see cref="StartListing"/>) when the inputs have choices for
    /// these commands, and otherwise at once with null. The hidden inputs are not listed: their choices are not shown (see <see cref="InputDialog"/>).
    /// </summary>
    private void WithInputChoices(
        IReadOnlyList<InputRequest> requests,
        IReadOnlyList<CommandEntry> commands,
        Action<IReadOnlyDictionary<string, InputChoicesOutcome>?> onReady)
    {
        IReadOnlyList<string> names = requests.Where(request => !request.Hidden).Select(request => request.Name).ToList();
        if (names.Count > 0 && _session.HasInputChoices(commands, names))
        {
            StartListing(commands, names, onReady);
            return;
        }

        onReady(null);
    }

    /// <summary>
    /// Lists the values of the inputs in the background (see <see cref="Session.RunInputChoicesAsync"/>), as an environment script preparation
    /// is run: the listing is shown on the message line and Esc cancels it. <paramref name="onListed"/> gets the outcomes on the UI thread when it
    /// completes; a cancelled listing starts nothing.
    /// </summary>
    private void StartListing(
        IReadOnlyList<CommandEntry> commands,
        IReadOnlyList<string> names,
        Action<IReadOnlyDictionary<string, InputChoicesOutcome>?> onListed)
    {
        var cancel = new CancellationTokenSource();
        Task<IReadOnlyDictionary<string, InputChoicesOutcome>> task = _session.RunInputChoicesAsync(commands, names, cancel.Token);
        TrackBackground(PreparationKind.Listing, commands, cancel, task, onListed);
    }

    /// <summary>Carries out an activation with the input and script values, and shows the session's message when it has one.</summary>
    private void ActivateWith(PreparedActivation prepared, IReadOnlyDictionary<string, string>? inputs, ScriptValues? values)
    {
        string? message = _session.Activate(prepared, inputs, values);
        if (message is not null)
        {
            ShowMessage(message);
        }
    }

    /// <summary>
    /// Runs the environment scripts of the commands in the background, so that the UI keeps running. The preparation is listed until it
    /// completes, which is handled on the UI thread (see <see cref="CompletePreparation"/>): <paramref name="onReady"/> gets the values when
    /// every script succeeded. While it is listed, its commands show "preparing env…" and Enter, Ctrl+R, Ctrl+C and the mode switch see it.
    /// </summary>
    /// <param name="kind">What the preparation is for.</param>
    /// <param name="commands">The commands the start is about to start.</param>
    /// <param name="inputs">The input values the scripts' arguments and environment use, as the session's preparation takes them.</param>
    /// <param name="onReady">Carries out the start, on the UI thread, with the script values.</param>
    private void StartPreparation(PreparationKind kind, IReadOnlyList<CommandEntry> commands, IReadOnlyDictionary<string, string>? inputs, Action<ScriptValues> onReady)
    {
        var cancel = new CancellationTokenSource();
        Task<EnvPreparation> task = _session.PrepareEnvAsync(commands, inputs, cancel.Token);
        TrackBackground(kind, commands, cancel, task, result =>
        {
            if (!result.Succeeded)
            {
                ShowMessage($"env script of {result.FailedOwnerLabel} failed: {result.Error}", error: true);
                return;
            }

            onReady(result.Values);
        });
    }

    /// <summary>
    /// Lists the background work (an environment script preparation or an input listing) of the commands: it is listed in progress until it
    /// completes, which is handled on the UI thread (see <see cref="CompletePreparation"/>), and <paramref name="onCompleted"/> gets its result.
    /// </summary>
    private void TrackBackground<T>(
        PreparationKind kind,
        IReadOnlyList<CommandEntry> commands,
        CancellationTokenSource cancel,
        Task<T> task,
        Action<T> onCompleted)
        where T : class
    {
        var preparation = new ActivePreparation(kind, commands, cancel);
        _preparations.Add(preparation);
        _list.SetNeedsDraw();
        _ = WaitForPreparation(preparation, task, onCompleted);
    }

    /// <summary>Waits for the work off the UI thread, then hands its outcome to the UI thread.</summary>
    private async Task WaitForPreparation<T>(ActivePreparation preparation, Task<T> task, Action<T> onCompleted)
        where T : class
    {
        T? result = null;
        Exception? failure = null;
        try
        {
            result = await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        Invoke(() => CompletePreparation(preparation, result, failure, onCompleted));
    }

    /// <summary>
    /// The outcome of a preparation, on the UI thread. Cancelled (by Ctrl+C, a committed quit or the controller's close): "Start cancelled", and
    /// nothing starts. A failed script: its message, and nothing starts; the session has written the failure into the commands' output. Success:
    /// <paramref name="onReady"/>. A preparation cancelled after its scripts finished is treated as cancelled, so that nothing starts after
    /// the user asked for it. While the host's close is being asked about the outcome is held and handled once it ends (see <see cref="AskToClose"/>),
    /// so that nothing starts behind them. An input listing that ends while a hosted controller is hidden is held too, since its dialog would
    /// show over another tab; <see cref="Activate"/> handles it. Ignored once the controller is closed.
    /// </summary>
    private void CompletePreparation<T>(ActivePreparation preparation, T? result, Exception? failure, Action<T> onReady)
        where T : class
    {
        if (_closed)
        {
            return;
        }

        if (_quitting || (!_active && preparation.Kind == PreparationKind.Listing))
        {
            _deferredCompletions.Add(() => CompletePreparation(preparation, result, failure, onReady));
            return;
        }

        _preparations.Remove(preparation);
        _list.SetNeedsDraw();
        bool cancelled = preparation.Cancel.IsCancellationRequested || failure is OperationCanceledException;
        preparation.Cancel.Dispose();
        if (cancelled)
        {
            ShowMessage(StartCancelledMessage);
            return;
        }

        if (failure is not null)
        {
            ShowMessage(failure is InvalidOperationException ? failure.Message : "Start failed: " + failure.Message, error: true);
            return;
        }

        if (result is null)
        {
            return;
        }

        try
        {
            onReady(result);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>Cancels the preparations that contain any of the commands. Their completions show "Start cancelled". True when one was cancelled.</summary>
    private bool CancelPreparationsOf(IReadOnlyList<CommandEntry> commands)
    {
        bool cancelled = false;
        foreach (ActivePreparation preparation in _preparations)
        {
            if (preparation.Commands.Any(command => commands.Contains(command)))
            {
                preparation.Cancel.Cancel();
                cancelled = true;
            }
        }

        return cancelled;
    }

    /// <summary>Cancels every preparation in progress. Their completions are ignored when the controller is closed.</summary>
    private void CancelAllPreparations()
    {
        foreach (ActivePreparation preparation in _preparations)
        {
            preparation.Cancel.Cancel();
        }
    }

    /// <summary>True when any of the commands is in a preparation or an input listing in progress (see <see cref="StartPreparation"/>, <see cref="StartListing"/>).</summary>
    private bool AnyPreparing(IReadOnlyList<CommandEntry> commands) =>
        _preparations.Any(preparation => preparation.Commands.Any(command => commands.Contains(command)));

    /// <summary>True when any of the commands is in an input listing in progress (see <see cref="StartListing"/>).</summary>
    private bool AnyListing(IReadOnlyList<CommandEntry> commands) =>
        _preparations.Any(preparation => preparation.Kind == PreparationKind.Listing && preparation.Commands.Any(command => commands.Contains(command)));

    /// <summary>
    /// True when the command's environment scripts are running before its start. The list shows it in the command's detail line. An input
    /// listing is not shown there: the message line shows it (see <see cref="ShowHints"/>).
    /// </summary>
    private bool IsPreparing(CommandEntry entry) =>
        _preparations.Any(preparation => preparation.Kind != PreparationKind.Listing && preparation.Commands.Contains(entry));

    /// <summary>
    /// What blocks the edit mode or the file's reload while a start is in progress: its environment scripts, or its input listing (the
    /// reason as the messages say it, after "Cannot switch to edit mode: " or "Cannot edit the file: "). Null when nothing is in progress.
    /// </summary>
    private string? PreparingBlockerReason()
    {
        if (_preparations.Count == 0)
        {
            return null;
        }

        return _preparations.Any(preparation => preparation.Kind != PreparationKind.Listing) ? PreparingReason : ListingReason;
    }

    /// <summary>Cancels the input listings in progress. Their starts are cancelled, and their completions say so (see <see cref="CompletePreparation"/>).</summary>
    private void CancelListings()
    {
        foreach (ActivePreparation preparation in _preparations)
        {
            if (preparation.Kind == PreparationKind.Listing)
            {
                preparation.Cancel.Cancel();
            }
        }
    }

    /// <summary>What a background preparation is for: an Enter start, the start of a Ctrl+R restart, or the listing of the input values of a start.</summary>
    private enum PreparationKind
    {
        Activation,
        Restart,
        Listing,
    }

    /// <summary>An environment script preparation in progress: what it is for, the commands it prepares for, and its cancellation.</summary>
    private sealed record ActivePreparation(PreparationKind Kind, IReadOnlyList<CommandEntry> Commands, CancellationTokenSource Cancel);

    /// <summary>What an input dialog is about: the group's path, the command's name, or "N commands".</summary>
    private static string TargetTitle(ActionTarget target) => target switch
    {
        GroupTarget group => GroupTree.PathText(group.Group, GroupOptions.Separator),
        CommandsTarget { Commands.Count: 1 } commands => commands.Commands[0].Name,
        _ => CommandsOf(target).Count + " commands",
    };

    /// <summary>
    /// Ctrl+C: gracefully stops the running commands of the target, without asking. When a command of the target is waiting for its environment
    /// scripts before a start, cancels those preparations instead, and stops nothing. A null target does nothing.
    /// </summary>
    private void StopTargets(ActionTarget? target)
    {
        if (target is null)
        {
            return;
        }

        if (CancelPreparationsOf(CommandsOf(target)))
        {
            return;
        }

        int stoppable = CommandsOf(target).Count(IsStoppable);
        if (stoppable == 0)
        {
            return;
        }

        try
        {
            if (target is GroupTarget group)
            {
                _session.Stop(group.Group);
            }
            else if (target is CommandsTarget commands)
            {
                _session.Stop(commands.Commands);
            }
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>Ctrl+R: restarts the target after a confirmation. A null target does nothing.</summary>
    private void RestartTargets(ActionTarget? target)
    {
        if (target is null)
        {
            return;
        }

        IReadOnlyList<CommandEntry> targetCommands = CommandsOf(target);
        int count = targetCommands.Count;
        if (count == 0)
        {
            return;
        }

        // The scripts of a start of these commands are running: a restart now would start them again on top of it.
        if (AnyPreparing(targetCommands))
        {
            ShowMessage(AnyListing(targetCommands) ? AlreadyListingMessage : AlreadyPreparingMessage);
            return;
        }

        // A second Ctrl+R while a restart of these commands is still waiting: most likely impatience or a slip, so ask rather
        // than start another restart or cancel the pending one. Without a pending restart, the restart is asked about at once.
        AskAboutPendingRestart(targetCommands, () => ConfirmRestart(target, count));
    }

    /// <summary>The restart's own question. Its answer continues in <see cref="StartRestart"/>, once it is given.</summary>
    private void ConfirmRestart(ActionTarget target, int count)
    {
        Confirm.Ask(_app, _window, "Restart", $"Restart {count} command(s)?", yes =>
        {
            if (yes)
            {
                StartRestart(target);
            }
        });
    }

    /// <summary>
    /// Carries on a confirmed restart: its inputs are asked for, then its environment scripts and the restart. The commands are looked up again,
    /// since the question was open for a while. Does nothing once the window is closed.
    /// </summary>
    private void StartRestart(ActionTarget target)
    {
        if (_closed)
        {
            return;
        }

        IReadOnlyList<CommandEntry> targetCommands = CommandsOf(target);
        if (targetCommands.Count == 0)
        {
            return;
        }

        if (AnyPreparing(targetCommands))
        {
            ShowMessage(AnyListing(targetCommands) ? AlreadyListingMessage : AlreadyPreparingMessage);
            return;
        }

        try
        {
            IReadOnlyList<InputRequest> requests = target switch
            {
                GroupTarget group => _session.InputsForRestart(group.Group),
                CommandsTarget commands => _session.InputsForRestart(commands.Commands),
                _ => Array.Empty<InputRequest>(),
            };
            IReadOnlyList<CommandEntry> starts = target is GroupTarget startsGroup
                ? _session.RestartStarts(startsGroup.Group)
                : _session.RestartStarts(((CommandsTarget)target).Commands);

            // The input values are listed first when the inputs have choices; the dialog then follows the listing.
            WithInputChoices(requests, starts, choices => ContinueRestart(target, requests, choices));
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>
    /// The input dialog of a restart, then its environment scripts and the restart. A cancelled dialog restarts nothing. <paramref name="choices"/>
    /// are the listed values of the inputs (null when none were listed). The rest runs in the dialog's callback (see <see cref="ContinueRestartWith"/>).
    /// </summary>
    private void ContinueRestart(ActionTarget target, IReadOnlyList<InputRequest> requests, IReadOnlyDictionary<string, InputChoicesOutcome>? choices)
    {
        if (requests.Count == 0)
        {
            ContinueRestartWith(target, null);
            return;
        }

        try
        {
            InputDialog.Ask(_app, _window, TargetTitle(target), requests, choices, inputs =>
            {
                if (inputs is not null)
                {
                    ContinueRestartWith(target, inputs);
                }
            });
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>
    /// Carries on a restart with the input values (null when it needs none): the commands that restart now are looked up, then their environment
    /// scripts run, then the restart. Does nothing once the window is closed.
    /// </summary>
    private void ContinueRestartWith(ActionTarget target, IReadOnlyDictionary<string, string>? inputs)
    {
        if (_closed)
        {
            return;
        }

        IReadOnlyList<CommandEntry> starts;
        try
        {
            starts = target is GroupTarget startsGroup
                ? _session.RestartStarts(startsGroup.Group)
                : _session.RestartStarts(((CommandsTarget)target).Commands);
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        // The scripts run before anything is stopped, so a failing script leaves the running commands as they are.
        if (_session.NeedsEnvScripts(starts))
        {
            StartPreparation(PreparationKind.Restart, starts, inputs, values => RestartWith(target, inputs, values));
            return;
        }

        RestartWith(target, inputs, null);
    }

    /// <summary>
    /// Registers the restart of the target with its input and script values, on the UI thread, and runs it (see <see cref="RunRestart"/>).
    /// A refusal of the registration is shown.
    /// </summary>
    private void RestartWith(ActionTarget target, IReadOnlyDictionary<string, string>? inputs, ScriptValues? values)
    {
        PreparedRestart prepared;
        try
        {
            // Registered here, on the UI thread, before the background task exists: a Stop, StopAll or quit that runs before
            // the task starts revokes it, so it starts nothing.
            prepared = target is GroupTarget preparedGroup
                ? _session.PrepareRestart(preparedGroup.Group, inputs, values)
                : _session.PrepareRestart(((CommandsTarget)target).Commands, inputs, values);
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        RunRestart(prepared);
    }

    /// <summary>Runs a prepared restart in the background, and shows its message when it completes.</summary>
    private void RunRestart(PreparedRestart prepared)
    {
        // Restart waits for processes to exit; it runs off the UI thread and reports back when it completes.
        _ = Task.Run(async () =>
        {
            string? message;
            bool failed = false;
            try
            {
                message = await _session.RunRestartAsync(prepared);
            }
            catch (OperationCanceledException)
            {
                // Revoked by Stop, force kill or quit before anything was started again.
                message = "Restart cancelled";
            }
            catch (Exception ex)
            {
                message = "Restart failed: " + ex.Message;
                failed = true;
            }

            if (message is not null)
            {
                Invoke(() => ShowMessage(message, failed));
            }
        });
    }

    /// <summary>
    /// When a pending restart already covers some of <paramref name="commands"/>, asks whether to keep waiting for it (the default) or to
    /// force-kill what it waits for so that it restarts now. The question is then the whole Ctrl+R: <paramref name="proceed"/> (the restart's own
    /// question) runs only when no restart is pending for them. Otherwise the answer is handled in the question's callback.
    /// </summary>
    private void AskAboutPendingRestart(IReadOnlyList<CommandEntry> commands, Action proceed)
    {
        IReadOnlyList<PendingRestart> pending;
        try
        {
            pending = _session.PendingRestartsOf(commands);
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (pending.Count == 0)
        {
            proceed();
            return;
        }

        string names = pending.Count == 1 ? $"'{pending[0].Command.Spec.Name}' is" : $"{pending.Count} commands are";
        string them = pending.Count == 1 ? "it" : "them";
        Confirm.Choose(
            _app,
            _window,
            "Restart already pending",
            $"{names} already restarting: waiting for {them} to stop.",
            ["_Keep waiting", "_Force kill now"],
            choice =>
            {
                // The handles of a restart that ended meanwhile match nothing any more, so such a force kill kills nothing (see
                // Session.ForceKillForPendingRestart).
                if (choice != 1 || _closed)
                {
                    return;
                }

                try
                {
                    _session.ForceKillForPendingRestart(pending);
                }
                catch (ArgumentException ex)
                {
                    ShowMessage(ex.Message, error: true);
                }
            });
    }

    private void ToggleLog(ListRow? focused)
    {
        if (focused is not CommandRow command)
        {
            return;
        }

        try
        {
            _session.ToggleLog(command.Entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            ShowMessage("Log: " + ex.Message, error: true);
        }

        UpdateFocusedViews();
    }

    /// <summary>
    /// Copies the command line of a command row: POSIX sh quoting, or PowerShell quoting on Windows. The copy carries the environment
    /// script values that are known (see <see cref="KnownEnvironmentOf"/>); when a script has not run, the message says it is not
    /// included. Secret values are left out of the copy (see <see cref="SecretNamesOf(ItemEntry)"/>), and the message says so. Group rows
    /// do nothing. Used by the list and the details strip.
    /// </summary>
    public void CopyCommandLine(ListRow? focused)
    {
        if (focused is not CommandRow command)
        {
            return;
        }

        bool windows = OperatingSystem.IsWindows();
        CommandLineFormatter.CopyOutcome outcome = CommandLineFormatter.CopyOf(
            command.Entry,
            windows,
            EffectiveEnv.Process(),
            Path.PathSeparator,
            KnownEnvironmentOf(command.Entry),
            SecretNamesOf(command.Entry));
        bool scriptsNotRun = EnvScriptsNotRunFor(command.Entry).Count > 0;
        string message = windows ? "Copied command line (PowerShell)" : "Copied command line";
        if (outcome.SecretsLeftOut)
        {
            message = scriptsNotRun
                ? "Copied; secret values and variables of env scripts without a successful run are left out"
                : "Copied; secret values are left out";
        }
        else if (scriptsNotRun)
        {
            message = "Copied; variables of env scripts without a successful run are not included";
        }

        // The command line cannot hold the stdin JSON, so the copy leaves it out and the message says so.
        if (command.Entry.Spec.StdinJson is not null)
        {
            message += "; stdin JSON not included";
        }

        CopyToClipboard(outcome.Line, message);
    }

    /// <summary>The secret names that apply to an item (see <see cref="Session.SecretNamesFor(ItemEntry)"/>): their values are masked in the info pane.</summary>
    internal IReadOnlySet<string> SecretNamesOf(ItemEntry item) => _session.SecretNamesFor(item);

    /// <summary>The secret names of a file (see <see cref="Session.SecretNamesFor(ConfigSource)"/>): their values are masked in the info pane.</summary>
    internal IReadOnlySet<string> SecretNamesOf(ConfigSource source) => _session.SecretNamesFor(source);

    /// <summary>The file levels and group values a command's launch is built from, with the environment script values that are known (see <see cref="Session.KnownLaunchEnvironment"/>).</summary>
    internal (IReadOnlyList<EnvLevel> FileLevels, IReadOnlyList<IReadOnlyDictionary<string, string?>?> GroupValues) KnownEnvironmentOf(CommandEntry entry) =>
        _session.KnownLaunchEnvironment(entry);

    /// <summary>The file levels and group values a group's directory is resolved from, with the environment script values that are known (see <see cref="Session.KnownGroupEnvironment"/>).</summary>
    internal (IReadOnlyList<EnvLevel> FileLevels, IReadOnlyList<IReadOnlyDictionary<string, string?>?> GroupValues) KnownGroupEnvironmentOf(GroupEntry group) =>
        _session.KnownGroupEnvironment(group);

    /// <summary>The labels of the environment scripts of an item that have no successful run, in run order. Empty when all of them have run.</summary>
    internal IReadOnlyList<string> EnvScriptsNotRunFor(ItemEntry item) =>
        _session.EnvScriptOwnersOf(item)
            .Where(owner => _session.LastEnvScriptRun(owner.Owner) is not { Result.Succeeded: true })
            .Select(owner => owner.Label)
            .ToList();

    /// <summary>The last run of an environment script, by its owner (a file or a group), or null when it has not run (see <see cref="Session.LastEnvScriptRun"/>).</summary>
    internal (DateTimeOffset FinishedAt, EnvScriptResult Result)? LastEnvScriptRunOf(object owner) => _session.LastEnvScriptRun(owner);

    /// <summary>
    /// Writes the text to the system clipboard with OSC 52 and shows <paramref name="successMessage"/>. Text over
    /// <see cref="Osc52.MaxBytes"/> is not copied.
    /// </summary>
    public void CopyToClipboard(string text, string successMessage)
    {
        if (!Osc52.Fits(text))
        {
            ShowMessage("Selection too large to copy", error: true);
            return;
        }

        _app.Driver?.WriteRaw(Osc52.Build(text));
        ShowMessage(successMessage);
    }

    /// <summary>
    /// Alt+Up/Down in edit mode: moves a command or a group (with everything below it) among its siblings. At either end, the
    /// session returns false and nothing happens. The structure change rebuilds the rows and keeps focus on the same entry.
    /// </summary>
    private void MoveItem(ListRow? focused, int delta)
    {
        if (focused is null)
        {
            return;
        }

        ItemEntry item = TreeRows.ItemOf(focused);
        if (RefuseReadOnly(item))
        {
            return;
        }

        try
        {
            _session.MoveItem(item, delta);
        }
        catch (InvalidOperationException ex)
        {
            ShowMessage(ex.Message, error: true);
        }
    }

    /// <summary>The quit flow of a close with the dialogs titled <paramref name="title"/>. It names the file in the question about running commands.</summary>
    private QuitFlow NewQuitFlow(string title) =>
        new(_app, _session, title, CancelAllPreparations, _dialogs.Choose, Path.GetFileName(_session.ConfigPath));

    /// <summary>
    /// The first step of a close that a host runs (see <see cref="CommandEditorSession"/>): asks about the running commands, with a dialog titled
    /// <paramref name="title"/>. Holds the completions from here until <see cref="FinishClose"/> or <see cref="CancelClose"/>. Returns false when
    /// the user chose to keep the controller open; then the hold is released already.
    /// </summary>
    public bool AskToClose(string title)
    {
        _quitting = true;
        _closeFlow = NewQuitFlow(title);
        _closeChoice = _closeFlow.AskAboutRunning();
        if (_closeChoice == QuitFlow.RunningChoice.Cancel)
        {
            ReleaseHold();
            return false;
        }

        return true;
    }

    /// <summary>The second step of a close that a host runs: carries out the answer to <see cref="AskToClose"/>. Returns false when the user stopped waiting.</summary>
    public bool FinishClose()
    {
        QuitFlow flow = _closeFlow ?? throw new InvalidOperationException("The close was not asked about; AskToClose comes first.");
        try
        {
            return flow.FinishRunning(_closeChoice);
        }
        finally
        {
            ReleaseHold();
        }
    }

    /// <summary>Abandons a close that a host runs after <see cref="AskToClose"/> returned true, because another session kept the host open. Nothing is stopped.</summary>
    public void CancelClose() => ReleaseHold();

    /// <summary>
    /// Ends the hold of a host's close, and handles the completions it held (see <see cref="RunDeferredCompletions"/>). The close state is
    /// forgotten with it.
    /// </summary>
    private void ReleaseHold()
    {
        _closeFlow = null;
        _closeChoice = null;
        _quitting = false;
        RunDeferredCompletions();
    }

    /// <summary>
    /// Handles the completions held while a close was being asked about, in the order they arrived. The list is emptied before the first one
    /// runs, so each one runs once, and none runs while a close is asked about again. A completion that is still held when it runs (for
    /// example, a listing while the controller is hidden) takes its place in the list again.
    /// </summary>
    private void RunDeferredCompletions()
    {
        Action[] completions = _deferredCompletions.ToArray();
        _deferredCompletions.Clear();
        foreach (Action completion in completions)
        {
            completion();
        }
    }

    /// <summary>
    /// Saves the configuration when it has changes. Errors are shown in a message box. Returns false on an error, and true otherwise. Used by the
    /// main window's Ctrl+S, F4, and the host's save of the tab.
    /// </summary>
    /// <remarks>
    /// A file without changes is left as it is: a save writes it anew, which loses the comments and the layout of a file written by hand. The errors
    /// found when it was loaded are shown again, since they still hold. A file that does not exist yet is created.
    /// </remarks>
    internal bool Save()
    {
        string file = Path.GetFileName(_session.ConfigPath);
        if (!_session.IsDirty && File.Exists(_session.ConfigPath))
        {
            if (_session.LoadErrors.Count > 0)
            {
                _dialogs.ShowError("Save", "Nothing was saved. Fix these first:\n" + string.Join(Environment.NewLine, _session.LoadErrors));
                return false;
            }

            ShowMessage("No changes to save");
            return true;
        }

        try
        {
            _session.Save();
        }
        catch (InvalidOperationException ex)
        {
            Confirm.Error(_app, _window, "Save", "Nothing was saved. Fix these first:\n" + ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Confirm.Error(_app, _window, "Save", $"Could not save {file}:\n" + ex.Message);
            return false;
        }

        ShowMessage("Saved " + file);
        return true;
    }

    /// <summary>Ctrl+N: a command in the focused row's group. Without groups there is nowhere to put it.</summary>
    private void AddCommand(ListRow? focused)
    {
        // Without a focused row (or with a file row focused) the command goes to the first group of the opened file. A focused base group is refused.
        GroupEntry? group = focused is null or FileRow ? GroupTree.Editable(_session.Groups).FirstOrDefault() : GroupOf(focused);
        if (group is null)
        {
            ShowMessage("Create a group first (Ctrl+G)");
            return;
        }

        if (RefuseReadOnly(group))
        {
            return;
        }

        CommandEntry? added = null;
        var dialog = new CommandDialog(
            _app,
            _session,
            "Add command",
            group,
            new CommandSpec(),
            editing: null,
            commit: (target, spec) =>
            {
                try
                {
                    added = _session.AddCommand(target, spec);
                    return null;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return ex.Message;
                }
            });

        RunDialog(dialog, () =>
        {
            if (added is not null)
            {
                FocusKey(added);
            }
        });
    }

    /// <summary>Ctrl+G: a new group. Its parent starts as the parent of the focused group or of the focused command's group.</summary>
    private void AddGroup(ListRow? focused)
    {
        // A top-level group is always allowed. A group inside a base group is not: the parent is refused.
        GroupEntry? defaultParent = TreeRows.DefaultParentFor(focused);
        if (defaultParent is not null && RefuseReadOnly(defaultParent))
        {
            return;
        }

        GroupEntry? added = null;
        var dialog = new GroupDialog(
            _app,
            _session,
            "Add group",
            editing: null,
            initialParent: defaultParent,
            initial: new GroupSettings(string.Empty, null, GroupMode.Parallel, null, null),
            commit: (parent, settings) =>
            {
                try
                {
                    added = _session.AddGroup(parent, settings);
                    return null;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return ex.Message;
                }
            });

        RunDialog(dialog, () =>
        {
            if (added is not null)
            {
                FocusKey(added);
            }
        });
    }

    private void EditFocused(ListRow? focused)
    {
        if (focused is not null && RefuseReadOnly(TreeRows.ItemOf(focused)))
        {
            return;
        }

        switch (focused)
        {
            case CommandRow command:
                EditCommand(command.Entry);
                break;
            case GroupRow group:
                EditGroup(group.Group);
                break;
        }
    }

    private void EditCommand(CommandEntry entry)
    {
        var dialog = new CommandDialog(
            _app,
            _session,
            "Edit command",
            entry.Group,
            entry.Spec,
            editing: entry,
            commit: (target, spec) =>
            {
                try
                {
                    _session.UpdateCommand(entry, spec, target);
                    return null;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return ex.Message;
                }
            });

        RunDialog(dialog, () => FocusKey(entry));
    }

    /// <summary>
    /// Enter or F2 on the opened file's row in edit mode: its top-level settings (env, baseEnv, secret and envScript). A base file's row
    /// is refused, as a base item is: its file is edited separately.
    /// </summary>
    private void EditFile(ConfigSource file)
    {
        if (file.IsBase)
        {
            ShowMessage($"'{file.DisplayPath}' is a base file; edit that file.");
            return;
        }

        var dialog = new FileDialog(
            _app,
            file,
            commit: settings =>
            {
                try
                {
                    _session.UpdateFileSettings(settings);
                    return null;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return ex.Message;
                }
            });

        RunDialog(dialog, () => FocusKey(file));
    }

    private void EditGroup(GroupEntry group)
    {
        var dialog = new GroupDialog(
            _app,
            _session,
            "Edit group",
            editing: group,
            initialParent: group.Parent,
            initial: new GroupSettings(
                group.Name,
                group.Description,
                group.Mode,
                group.Cwd,
                group.Env,
                group.Expanded,
                group.EnvScript,
                group.Secret),
            commit: (parent, settings) =>
            {
                try
                {
                    _session.UpdateGroup(group, settings, parent);
                    return null;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    return ex.Message;
                }
            });

        RunDialog(dialog, () => FocusKey(group));
    }

    /// <summary>
    /// Del in run mode: clears the in-memory output of the target's commands (see <see cref="CommandOutput.ClearOutput"/>), keeping
    /// partial lines, runs and logs. No confirmation, as nothing is lost from the log. A null target does nothing.
    /// </summary>
    private void ClearOutputs(ActionTarget? target)
    {
        if (target is null)
        {
            return;
        }

        foreach (CommandEntry entry in CommandsOf(target))
        {
            entry.Process.Output.ClearOutput();
        }

        _output.SetNeedsDraw();
    }

    /// <summary>Delete, in edit mode: asks first. A base item is refused before that; a refusal from the session is shown as an error.</summary>
    private void DeleteFocused(ListRow? focused)
    {
        if (focused is not null && RefuseReadOnly(TreeRows.ItemOf(focused)))
        {
            return;
        }

        try
        {
            switch (focused)
            {
                case CommandRow command:
                    Confirm.Ask(_app, _window, "Delete", $"Delete command '{command.Entry.Spec.Name}'?", yes =>
                    {
                        if (yes)
                        {
                            RemoveConfirmed(() => _session.RemoveCommand(command.Entry));
                        }
                    });
                    break;

                case GroupRow group:
                    Confirm.Ask(_app, _window, "Delete", GroupTree.DeleteQuestion(group.Group), yes =>
                    {
                        if (yes)
                        {
                            RemoveConfirmed(() => _session.RemoveGroup(group.Group));
                        }
                    });
                    break;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Confirm.Error(_app, _window, "Delete", ex.Message);
        }
    }

    /// <summary>
    /// Removes what the user confirmed. The question was open for a while, so a refusal (the item is gone, or the session says no) is shown as an
    /// error. Does nothing once the window is closed.
    /// </summary>
    private void RemoveConfirmed(Action remove)
    {
        if (_closed)
        {
            return;
        }

        try
        {
            remove();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Confirm.Error(_app, _window, "Delete", ex.Message);
        }
    }

    /// <summary>
    /// Runs an add or edit dialog in the window's tab (see <see cref="DialogScope.Show{TDialog}"/>). <paramref name="committed"/> runs once it
    /// closes, only when it committed.
    /// </summary>
    private void RunDialog<TDialog>(TDialog dialog, Action committed)
        where TDialog : Dialog<bool>, IScopedDialog
    {
        DialogScope.Show(_app, _window, dialog, closed =>
        {
            if (closed.Result == true)
            {
                committed();
            }
        });
    }

    /// <summary>Moves the focus to the row of a group or command, if it is in the list. A hidden row gives the focus to its header.</summary>
    private void FocusKey(object key)
    {
        if (key is ItemEntry item && TreeRows.FocusHeaderFor(item, _collapsed) is { } header)
        {
            key = header;
        }

        int index = IndexOfKey(key);
        if (index >= 0)
        {
            FocusRowIndex(index);
            UpdateFocusedViews();
        }
    }

    /// <summary>Shows the refusal when the item comes from a base file, and returns true. False (nothing shown) for an editable item.</summary>
    private bool RefuseReadOnly(ItemEntry item)
    {
        string? text = item.ReadOnlyMessage;
        if (text is null)
        {
            return false;
        }

        ShowMessage(text);
        return true;
    }

    /// <summary>
    /// Shows a message on the message line, in place of the status, for its time: an error in the error colour, and otherwise plain. The
    /// hints stay. The status comes back when the message expires (see <see cref="RefreshFastState"/>).
    /// </summary>
    /// <param name="text">The message.</param>
    /// <param name="error">Whether the message reports a failure, such as an exception's message or a failed start.</param>
    private void ShowMessage(string text, bool error = false)
    {
        _message = text;
        _messageUntil = DateTimeOffset.UtcNow + MessageDuration;
        _messageLine.ShowMessage(text, error);
    }

    /// <summary>Removes the message, if one is shown, and the status comes back on the message line.</summary>
    private void ClearMessage()
    {
        _message = null;
        _messageLine.ClearMessage();
    }

    /// <summary>
    /// Shows the status on the message line and the hints on the last row. The status is the file the focused row comes from, or the input
    /// listing while one runs; the position is the mode. Each text is set only when it changed, as the hints are.
    /// </summary>
    private void ShowHints()
    {
        string status = StatusText();
        if (status != _shownStatus)
        {
            _shownStatus = status;
            _messageLine.SetStatus(status);
        }

        string position = IsEditMode ? "[edit]" : "[run]";
        if (position != _shownPosition)
        {
            _shownPosition = position;
            _messageLine.SetPosition(position);
        }

        Hint left = PaletteCommands.HintLeft(CurrentActionState());
        if (left.Text == _shownHints)
        {
            return;
        }

        _shownHints = left.Text;
        _hints.Show(left, PaletteCommands.HintRight);
    }

    /// <summary>
    /// The text of the hint left of "^Q Quit" for the focus now, as the palette's keys (see <see cref="PaletteCommands.HintLeft"/>). The hints
    /// line shows the search keys in its place while the find field has the focus (see <see cref="HintsLine.Follow"/>).
    /// </summary>
    private string HintLeft() => PaletteCommands.HintLeft(CurrentActionState()).Text;

    /// <summary>
    /// The status on the message line: the input listing while one runs (see <see cref="StartListing"/>), otherwise the file the focused row comes
    /// from. The file is named only when the configuration has a base file: its display path, and " (base, read-only)" for a base file. With no
    /// base file, or no focused row, it is empty.
    /// </summary>
    private string StatusText()
    {
        if (_preparations.Any(preparation => preparation.Kind == PreparationKind.Listing))
        {
            return ListingStatus;
        }

        if (!_session.Sources.Any(source => source.IsBase))
        {
            return string.Empty;
        }

        ConfigSource? source = FocusedRow switch
        {
            FileRow file => file.Source,
            GroupRow group => group.Group.Source,
            CommandRow command => command.Entry.Source,
            _ => null,
        };
        return source is null ? string.Empty
            : source.IsBase ? source.DisplayPath + " (base, read-only)"
            : source.DisplayPath;
    }

    /// <summary>
    /// The target the Enter hint describes: the list's target (the marks, or the focused row) when the list has the focus, and
    /// the shown command when the info or output pane has it, as <see cref="OnShownCommandKey"/> acts on. With no pane focused,
    /// null: Enter does not reach the list then, so it does nothing that the hint could name.
    /// </summary>
    private ActionTarget? HintTarget() => FocusedCopyPane() switch
    {
        CopyPane.List => TargetOf(FocusedRow),
        CopyPane.Details or CopyPane.Output => ShownTarget(),
        _ => null,
    };

    /// <summary>True when an environment script applies to the row: a group or a command row with one (see <see cref="Session.EnvScriptOwnersOf"/>).</summary>
    private bool EnvScriptsApplyTo(ListRow? row) => row switch
    {
        GroupRow group => _session.EnvScriptOwnersOf(group.Group).Count > 0,
        CommandRow command => _session.EnvScriptOwnersOf(command.Entry).Count > 0,
        _ => false,
    };

    /// <summary>
    /// The state that the hint bar and the command palette are computed from, for the focused pane and row, in the session's mode. Computed
    /// once per call, so the two always agree (see <see cref="PaletteCommands"/>). The target and the labels are those the keys act on:
    /// the list's target (the marks, or the focused row) with the list focused, and the shown command with the info or output pane focused.
    /// </summary>
    private ActionState CurrentActionState()
    {
        CopyPane pane = FocusedCopyPane();
        ListRow? focused = FocusedRow;
        ActionTarget? target = HintTarget();
        IReadOnlyList<CommandEntry> targets = target is null ? Array.Empty<CommandEntry>() : CommandsOf(target);
        var enterTargets = targets
            .Select(e => new EnterTarget(e.Process.Snapshot.State, e.Process.Snapshot.HasLeftovers, e.Process.CanStart))
            .ToList();
        GroupEntry? hintGroup = target switch
        {
            GroupTarget group => group.Group,
            CommandsTarget when targets.Count > 0 => targets[0].Group,
            _ => null,
        };
        bool sequenceRunning = hintGroup is { Mode: GroupMode.Sequential, IsSequenceRunning: true };
        // An exclusive group row refuses a start as a whole (Session.Activate), like a running sequence.
        bool exclusiveRow = target is GroupTarget { Group.Mode: GroupMode.Exclusive };

        return new ActionState(
            EditMode: IsEditMode,
            Pane: pane,
            Row: RowKindOf(focused),
            EnterLabel: EnterHint.Describe(enterTargets, sequenceRunning || exclusiveRow),
            EnvScripts: EnvScriptsApplyTo(pane == CopyPane.List ? focused : ShownRow),
            CopyLabel: CopyHint.Describe(pane, hasSelection: SelectionToCopy(), hasCommand: ShownRow is not null, hasLine: _output.HasLines),
            Dirty: _session.IsDirty,
            EditsFile: focused is FileRow { Source.IsBase: false });
    }

    private static RowKind RowKindOf(ListRow? row) => row switch
    {
        CommandRow => RowKind.Command,
        GroupRow => RowKind.Group,
        FileRow => RowKind.File,
        _ => RowKind.None,
    };

    /// <summary>
    /// Ctrl+F1: the command palette, with the commands that the focus and the row allow (see <see cref="PaletteCommands"/>). While the
    /// search field has the focus, the focus first moves to the pane the search acts on, so the commands are those of that pane and a
    /// chosen key reaches it rather than typing into the field. Cancelling the palette gives the focus back to the field.
    /// </summary>
    private void ShowPalette() => CommandPalette.Show(_app, _searchBar, FocusSearchPane, () => PaletteCommands.Build(CurrentActionState()));

    /// <summary>
    /// Shows the hints of the new mode after a switch. A message still shown is dropped: it was about the mode that was left (for
    /// example an earlier refusal to switch), and the bar must show the keys of the new mode at once.
    /// </summary>
    private void RefreshHints()
    {
        ClearMessage();
        ShowHints();
    }

    /// <summary>The pane that c acts on: the focused one, or None when neither the list nor the info or output pane has the focus.</summary>
    private CopyPane FocusedCopyPane() =>
        _list.HasFocus ? CopyPane.List
        : _details.HasFocus ? CopyPane.Details
        : _output.HasFocus ? CopyPane.Output
        : CopyPane.None;

    /// <summary>True when the info or output pane has a selection, which c copies first. Other panes have none.</summary>
    private bool SelectionToCopy() => _details.HasFocus ? _details.HasSelection : _output.HasFocus && _output.HasSelection;
}
