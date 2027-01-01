using Cfgedit.Core;
using Cfgedit.Tui;
using Dbx.Core;
using Dbx.Core.Activity;
using Dbx.Core.Catalog;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Language;
using Dbx.Core.Providers;
using Dbx.Core.Schema;
using Dbx.Core.TransactionLogs;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The borderless main window. The first row holds the connection selector (the name of the selected connection, a button that lists the open
/// connections) and, after it, the tabs of the selected connection: query tabs and built-in tabs. The second row is a rule (<see cref="TabRule"/>)
/// that separates the top row from the panes. Below the rule is the editor, one <see cref="QueryEditor"/> per query tab with only the selected
/// one visible, then the results pane; a selected built-in tab shows its <see cref="BuiltInTabView"/> in the same rows instead. The key hints are
/// on the last row. Without a connection the rows below the rule show <c>No connection open.</c>; with a connection and no tab, the editor shows <c>No query open.</c>.
/// The window handles the application keys (see <see cref="DbxHints"/>) before the focused view gets them, so they work from the editor too.
/// </summary>
/// <remarks>
/// The text of each query tab is kept in sync with its editor: the editor's content changes set <see cref="QueryTab.Text"/>. A message (for
/// example a config that does not load) replaces the left part of the hints row until the next key. F4 edits the config file in cfgedit and,
/// after a save, loads it again: the open tabs stay as they are.
/// </remarks>
internal sealed partial class MainWindow : Window, IGridSearchHost
{
    /// <summary>The rows at the top of the window: the top row (the connection selector and the query tabs) and the rule under it.</summary>
    private const int TabRows = 2;

    private readonly IApplication _app;
    private readonly Func<IApplication, string, HostedEditorOptions, HostedEditResult> _editFile;
    private readonly Func<string, (DbxConfig? Value, string? Error)> _reload;
    private readonly Func<DbxConfig, IConnectionTester> _testers;
    private readonly Func<DbxConfig, IQueryRunnerFactory> _runnerFactories;
    private readonly Func<DbxConfig, ISchemaLoader> _schemaLoaders;
    private readonly Func<TimeSpan> _clock;
    private readonly HostedEditorOptions _editOptions;
    private readonly DropDownTitle _selector = new();
    private readonly TabBar _queryBar = new();
    private readonly TabRule _rule = new();
    private readonly View _panes = new();
    private readonly View _builtIns = new();
    private readonly Func<ProviderInfo, IReadOnlyList<BuiltInTabDefinition>> _builtInTabs;
    private readonly Func<DbxConfig, ICatalogLoader> _catalogLoaders;
    private ICatalogLoader _catalogLoader = null!;
    private readonly Func<DbxConfig, IActivityLoader> _activityLoaders;
    private IActivityLoader _activityLoader = null!;
    private readonly Func<DbxConfig, ITransactionLogLoader> _transactionLogLoaders;
    private ITransactionLogLoader _transactionLogLoader = null!;
    private readonly View _editorArea = new();
    private readonly ResultsDivider _divider = new();
    private readonly ResultsPane _results;
    private readonly GridSearchController _search;
    private readonly TextAreaSearch _textSearch;
    private readonly CenteredText _noConnection = new("No connection open. Ctrl+O opens one.");
    private readonly CenteredText _noQuery = new("No query open. Ctrl+N opens one.");
    private readonly HintsLine _hints = new();
    private readonly Dictionary<QueryTab, QueryEditor> _editors = new();
    private readonly Dictionary<BuiltInTab, BuiltInTabView> _builtInViews = new();
    private QueryEditor? _shown;
    private BuiltInTabView? _shownBuiltIn;
    private string? _message;
    private bool _startupShown;

    /// <summary>Creates the window for a configuration. No connection is open yet.</summary>
    /// <param name="app">The running application: the dialogs and the palette run on it.</param>
    /// <param name="config">The configuration the window was opened with.</param>
    /// <param name="editFile">Edits a file in cfgedit (F4), or null for <see cref="HostedEditor.Edit"/>. Tests pass their own.</param>
    /// <param name="reload">Loads the config file again after a save: the config, or the message when it does not load. Null for the file loader.</param>
    /// <param name="testers">Makes the tester of a configuration for the connections dialog, each time it is shown. Null for <see cref="ConnectionTester"/>.</param>
    /// <param name="runners">Makes the runners of the query tabs for a configuration: each reload or save of the config makes a new one, and a tab's first run uses the current one. Null for <see cref="SessionQueryRunnerFactory"/>.</param>
    /// <param name="schemas">Makes the schema loader of a configuration, as <paramref name="runners"/> makes the runners: a connection tab keeps the loader it was opened with. Null for <see cref="CoreSchemaLoader"/> over the configuration's <see cref="SchemaLoader"/>, which shares its <see cref="ConnectionOpener"/> with the runners.</param>
    /// <param name="clock">The clock of the runs, for the elapsed time while a run runs. Null for the process's own clock.</param>
    /// <param name="writeRaw">Writes a raw control sequence to the terminal, for the copies. Null for the application driver's.</param>
    /// <param name="builtInTabs">The built-in tabs a provider offers, for the connections of the window. Null for <see cref="BuiltInTabs.For"/>. Tests pass their own.</param>
    /// <param name="catalogs">Makes the catalog loader of a configuration, for the Tables and views tab: a view keeps the loader it was made with. Null for <see cref="CoreCatalogLoader"/> over a <see cref="CatalogLoader"/> that shares the configuration's <see cref="ConnectionOpener"/>.</param>
    /// <param name="activities">Makes the activity loader of a configuration, for the Sessions tab: a view keeps the loader it was made with. Null for <see cref="CoreActivityLoader"/> over an <see cref="ActivityLoader"/> that shares the configuration's <see cref="ConnectionOpener"/>.</param>
    /// <param name="transactionLogs">Makes the transaction log loader of a configuration, for the Transaction logs tab, as <paramref name="activities"/> does. Null for <see cref="CoreTransactionLogLoader"/>.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public MainWindow(
        IApplication app,
        DbxConfig config,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile = null,
        Func<string, (DbxConfig? Value, string? Error)>? reload = null,
        Func<DbxConfig, IConnectionTester>? testers = null,
        Func<DbxConfig, IQueryRunnerFactory>? runners = null,
        Func<DbxConfig, ISchemaLoader>? schemas = null,
        Func<TimeSpan>? clock = null,
        Action<string>? writeRaw = null,
        Func<ProviderInfo, IReadOnlyList<BuiltInTabDefinition>>? builtInTabs = null,
        Func<DbxConfig, ICatalogLoader>? catalogs = null,
        Func<DbxConfig, IActivityLoader>? activities = null,
        Func<DbxConfig, ITransactionLogLoader>? transactionLogs = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(config);

        _app = app;
        Config = config;
        _editFile = editFile ?? HostedEditor.Edit;
        _reload = reload ?? LoadConfig;
        _testers = testers ?? (configuration => new ConnectionTester(configuration));
        _runnerFactories = runners ?? (configuration => (IQueryRunnerFactory)new SessionQueryRunnerFactory(OpenerFor(configuration)));
        _schemaLoaders = schemas ?? (configuration => (ISchemaLoader)new CoreSchemaLoader(new SchemaLoader(OpenerFor(configuration))));
        _builtInTabs = builtInTabs ?? BuiltInTabs.For;
        _catalogLoaders = catalogs ?? (configuration => new CoreCatalogLoader(new CatalogLoader(OpenerFor(configuration))));
        _activityLoaders = activities ?? (configuration => new CoreActivityLoader(new ActivityLoader(OpenerFor(configuration))));
        _transactionLogLoaders = transactionLogs ?? (configuration => new CoreTransactionLogLoader(new TransactionLogLoader(OpenerFor(configuration))));
        _runnerFactory = _runnerFactories(config);
        _schemaLoader = _schemaLoaders(config);
        _catalogLoader = _catalogLoaders(config);
        _activityLoader = _activityLoaders(config);
        _transactionLogLoader = _transactionLogLoaders(config);
        _clock = clock ?? ProcessClock;
        WriteRaw = writeRaw ?? (sequence => _app.Driver?.WriteRaw(sequence));
        _results = new ResultsPane(app);
        _search = new GridSearchController(this);
        _textSearch = new TextAreaSearch(() => _shown, ShowTextSearchBar);
        _hints.Follow(_search.Bar);
        _hints.Follow(_textSearch.Bar);
        _editOptions = new HostedEditorOptions("dbx", new Uri(DbxConfig.SchemaUri), [new DbxConfigCheck()]);

        // No outer frame: the tabs, the panes and the hints fill the whole window.
        BorderStyle = LineStyle.None;

        // The selector is the top row's start: its click opens the menu of the open connections, at its bottom-left cell. The query tabs follow it.
        _selector.X = 0;
        _selector.Y = 0;
        _selector.Clicked += ShowConnectionMenu;
        Add(_selector);

        _queryBar.X = Pos.Right(_selector);
        _queryBar.Y = 0;
        _queryBar.Width = Dim.Fill();
        _queryBar.Height = 1;
        _queryBar.TabSelected += index =>
        {
            Workspace.SelectTab(index);
            Refresh();
        };
        _queryBar.TabCloseRequested += CloseTab;
        _queryBar.TabContextRequested += ShowTabMenu;
        Add(_queryBar);

        // The rule takes the row under the top row, always, so the panes start at the same row with or without a connection.
        _rule.X = 0;
        _rule.Y = 1;
        _rule.Width = Dim.Fill();
        _rule.Height = 1;
        Add(_rule);

        // The panes fill the rows between the tab rows and the hints. The editor gets EditorRows of them; the divider and the results take the rest.
        // A view can take the focus only when its SuperView can, so the two containers between the window and the editors and the results pane
        // are focusable too; they take no focus of their own.
        _panes.CanFocus = true;
        _editorArea.CanFocus = true;
        _panes.X = 0;
        _panes.Y = TabRows;
        _panes.Width = Dim.Fill();
        _panes.Height = Dim.Fill(1);

        // The built-in tab's views fill the rows of the panes, and only one of the two containers is visible at a time.
        _builtIns.CanFocus = true;
        _builtIns.X = 0;
        _builtIns.Y = TabRows;
        _builtIns.Width = Dim.Fill();
        _builtIns.Height = Dim.Fill(1);
        _builtIns.Visible = false;
        Add(_builtIns);
        _editorArea.X = 0;
        _editorArea.Y = 0;
        _editorArea.Width = Dim.Fill();
        _editorArea.Height = Dim.Func(_ => EditorRows(_panes.Viewport.Height), _panes);
        _noQuery.X = 0;
        _noQuery.Y = 0;
        _noQuery.Width = Dim.Fill();
        _noQuery.Height = Dim.Fill();
        _editorArea.Add(_noQuery);
        _divider.X = 0;
        _divider.Y = Pos.Bottom(_editorArea);
        _divider.Width = Dim.Fill();
        _divider.Height = 1;
        _results.X = 0;
        _results.Y = Pos.Bottom(_divider);
        _results.Width = Dim.Fill();
        _results.Height = Dim.Fill();
        _panes.Add(_editorArea, _divider, _results);
        Add(_panes);

        _noConnection.X = 0;
        _noConnection.Y = TabRows;
        _noConnection.Width = Dim.Fill();
        _noConnection.Height = Dim.Fill(1);
        Add(_noConnection);

        // The search bars sit on the row above the hints: the grid's and the query editor's, of which one is open at a time. Each is hidden until a
        // search opens, and the panes give the row to the open one (see ShowSearchBar and ShowTextSearchBar).
        _search.Bar.X = 0;
        _search.Bar.Y = Pos.AnchorEnd(2);
        _search.Bar.Width = Dim.Fill();
        _search.Bar.Height = 1;
        _search.Bar.Visible = false;
        Add(_search.Bar);
        _textSearch.Bar.X = 0;
        _textSearch.Bar.Y = Pos.AnchorEnd(2);
        _textSearch.Bar.Width = Dim.Fill();
        _textSearch.Bar.Height = 1;
        _textSearch.Bar.Visible = false;
        Add(_textSearch.Bar);

        // The connection menu opens from the search fields too: the bars pass its key on to the window.
        _search.Bar.PassThroughKeys.Add(Key.D.WithAlt);
        _textSearch.Bar.PassThroughKeys.Add(Key.D.WithAlt);

        _hints.X = 0;
        _hints.Y = Pos.AnchorEnd(1);
        _hints.Width = Dim.Fill();
        _hints.Height = 1;
        Add(_hints);

        _divider.TabSelected += tab =>
        {
            SelectedResults()?.SelectTab(tab);
            Refresh();
        };
        _results.SelectionChanged += Refresh;
        _results.CopyRequested += CopyText;
        _results.HasFocusChanged += (_, _) => RefreshHints();
        _results.EditorRequested += () => _shown?.SetFocus();
        _results.FindRequested += () => _search.Open(focusBar: true);
        _results.FindNextRequested += backward => _search.Find(next: !backward);

        Refresh();
    }

    /// <summary>The configuration the window shows. Replaced when a save of the config file loads.</summary>
    public DbxConfig Config { get; private set; }

    /// <summary>The workspace: the open connections and their query tabs.</summary>
    public Workspace Workspace { get; } = new();

    /// <summary>Whether the user quit the window, as opposed to the application ending another way.</summary>
    public bool QuitRequested { get; private set; }

    /// <summary>
    /// The number of rows of the editor out of <paramref name="area"/> rows between the tab rows and the hints: 40 percent, at least 3 rows, and
    /// never more than the area. The divider and the results take the rest.
    /// </summary>
    /// <param name="area">The rows between the tab rows and the hints.</param>
    internal static int EditorRows(int area) => area <= 0 ? 0 : Math.Min(area, Math.Max(3, area * 2 / 5));

    /// <summary>The editor of a query tab, or null when the tab is not open.</summary>
    /// <param name="query">The query tab.</param>
    internal QueryEditor? EditorFor(QueryTab query) => _editors.GetValueOrDefault(query);

    /// <summary>The message shown in place of the hints, or null.</summary>
    internal string? Message => _message;

    /// <summary>The results pane, which F6 moves the focus to.</summary>
    internal View ResultsView => _results;

    /// <summary>The search of the shown result set: its bar and its state.</summary>
    internal GridSearchController Search => _search;

    /// <summary>The search of the shown query editor's text: its bar and its state.</summary>
    internal TextAreaSearch TextSearch => _textSearch;

    /// <summary>
    /// Opens a connection as a new connection tab and selects it. Its one tab is the Tables and views tab when the provider offers it, else the
    /// first query tab, <c>Query 1</c>. The next step's connections dialog calls this.
    /// </summary>
    /// <param name="spec">The connection to open.</param>
    /// <returns>The new connection tab.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is <c>null</c>.</exception>
    public ConnectionTab OpenConnection(ConnectionSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);

        bool offersTables = _builtInTabs(spec.ProviderInfo).Any(definition => definition.Kind == BuiltInTabs.TablesAndViews);
        ConnectionTab tab = Workspace.OpenConnection(spec, offersTables ? BuiltInTabs.TablesAndViews : null);
        OpenSchema(tab);
        Refresh();
        return tab;
    }

    /// <summary>
    /// At startup: shows the connections dialog once, when no connection is open. When the configuration has no connections at all, the add
    /// dialog is shown instead. Called on the UI thread once the window runs. Later calls do nothing.
    /// </summary>
    public void OpenConnectionsAtStartup()
    {
        if (_startupShown || Workspace.ConnectionTabs.Count > 0)
        {
            return;
        }

        _startupShown = true;
        if (Config.Connections.Count == 0)
        {
            AddFirstConnection();
            return;
        }

        ShowConnections();
    }

    /// <summary>Shows a message in place of the hints until the next key. Used for results that the window cannot show as a dialog.</summary>
    /// <param name="message">The message.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is <c>null</c>.</exception>
    public void ShowMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        _message = message;
        RefreshHints();
    }

    /// <summary>Shows or hides the search bar's row. The panes give it their last row while it is open, so the editor and the results shrink by one row.</summary>
    /// <param name="open">True to show the bar.</param>
    void IGridSearchHost.ShowSearchBar(bool open)
    {
        if (open)
        {
            _textSearch.Close();
        }

        _search.Bar.Visible = open;
        _panes.Height = Dim.Fill(open ? 2 : 1);
        SetNeedsLayout();
    }

    /// <summary>
    /// Shows or hides the query editor's search bar, on the row the grid's bar takes: the panes give it their last row while it is open. The grid's
    /// search closes first, as the two bars are never open together.
    /// </summary>
    /// <param name="open">True to show the bar.</param>
    private void ShowTextSearchBar(bool open)
    {
        if (open)
        {
            _search.Close();
        }

        _textSearch.Bar.Visible = open;
        _panes.Height = Dim.Fill(open ? 2 : 1);
        SetNeedsLayout();
    }

    /// <summary>Gives the focus back to the results pane.</summary>
    void IGridSearchHost.FocusGrid() => _results.SetFocus();

    /// <summary>Shows a message in place of the hints, until the next key.</summary>
    /// <param name="text">The message.</param>
    void IGridSearchHost.ShowMessage(string text) => ShowMessage(text);

    /// <summary>The shown result set, or null when Messages or the placeholder is shown.</summary>
    IGridModel? IGridSearchHost.ShownModel => _results.ShownSet;

    /// <summary>Sets the cells the results grid draws as search matches.</summary>
    /// <param name="match">The function that says whether the visible cell at a row and a column matches, or null.</param>
    void IGridSearchHost.SetHighlights(Func<int, int, bool>? match) => _results.SetHighlights(match);

    /// <summary>Draws the results grid again, after its cursor was moved by the search.</summary>
    void IGridSearchHost.RedrawGrid() => _results.RedrawGrid();

    /// <summary>The results pane's counter of the shown results, which changes each time it shows them (the search applies its results to one set).</summary>
    long IGridSearchHost.ModelVersion => _results.ShownVersion;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (_message is not null)
        {
            _message = null;
            RefreshHints();
        }

        if (InsertKeys.Read(key) == InsertKeys.Entry && _results.HasFocus && Workspace.SelectedQueryTab is not null && _results.ShownSet is not null)
        {
            OpenResultDraft();
            return true;
        }

        // Esc in the results pane closes an open search. In the bar, Esc is the bar's own: it clears the field, and then closes the bar.
        if (key == Key.Esc && _search.IsOpen && _results.HasFocus)
        {
            _search.Close();
            return true;
        }

        // Esc in the query editor closes an open text search. The editor has taken Esc first when its completion popup is open, so the popup closes
        // before the bar.
        if (key == Key.Esc && _shown is { HasFocus: true } && _textSearch.HandleEscape())
        {
            return true;
        }

        // Esc keeps Terminal.Gui's default Quit binding so that dialogs can be cancelled with it. In the main window an Esc that no view
        // took does nothing; it is taken here, as otherwise it would quit dbx without the quit flow's prompt.
        if (key == Key.Esc)
        {
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            // From a search bar the palette's commands are those of the content it searches, and the chosen key goes to that content (the field would
            // type it): the results pane for the grid's bar, the query editor for the text's.
            if (_search.Bar.HasFieldFocus)
            {
                CommandPalette.Show(_app, _search.Bar, () => _results.SetFocus(), WindowPaletteCommands, dismissOutside: true);
            }
            else if (_textSearch.Bar.HasFieldFocus)
            {
                CommandPalette.Show(_app, _textSearch.Bar, () => _shown?.SetFocus(), WindowPaletteCommands, dismissOutside: true);
            }
            else
            {
                CommandPalette.Show(_app, WindowPaletteCommands(), dismissOutside: true);
            }

            return true;
        }

        // Tab and Shift+Tab from the editor move the focus to the results pane. The window sees a key only after the focused view has declined
        // it, so a view that takes Tab itself keeps it; the pane takes Tab in its own OnKeyDown (see ResultsPane).
        if ((key == Key.Tab || key == Key.Tab.WithShift) && _shown is { HasFocus: true })
        {
            _results.FocusFromEditor(backward: key == Key.Tab.WithShift);
            return true;
        }

        // A tab chord comes in the form the terminal sent it (see DbxHints.Canonical); every other key is found as it is.
        // The results commands belong to the results pane, which takes their keys when it has the focus; the window does not take them.
        DbxCommand? command = DbxHints.Find(DbxHints.Canonical(key) ?? key);
        if (command is null || command.ResultsOnly)
        {
            return base.OnKeyDown(key);
        }

        // The search keys belong to the query editor when it has the focus (the results pane takes its own, see ResultsPane). Elsewhere, and with no
        // search available, they are not taken, so that a built-in tab keeps its own Ctrl+F.
        CommandState state = State();
        if (IsSearchAction(command.Action) && !(_shown is { HasFocus: true } && command.Available(state)))
        {
            return base.OnKeyDown(key);
        }

        // A key whose command is not available does nothing; it is still taken, so that it does not reach the editor. F5 while a query runs says why.
        if (command.Available(state))
        {
            Run(command.Action);
        }
        else if (command.Action == DbxAction.Run && state.Running)
        {
            ShowMessage("A query is already running in this tab.");
        }

        return true;
    }

    // Performs a command. The views are refreshed after each change of the workspace.
    private void Run(DbxAction action)
    {
        switch (action)
        {
            case DbxAction.ConnectionMenu:
                ShowConnectionMenu();
                break;
            case DbxAction.Connections:
                ShowConnections();
                break;
            case DbxAction.NewQuery:
                Workspace.NewQuery();
                Refresh();
                break;
            case DbxAction.CloseQuery:
                CloseTab();
                break;
            case DbxAction.CloseConnection:
                CloseConnection();
                break;
            case DbxAction.Run:
                _shown?.CloseCompletion();
                RunQuery();
                break;
            case DbxAction.Definition:
                ShowDefinition();
                break;
            case DbxAction.Complete:
                CompleteInEditor();
                break;
            case DbxAction.Find:
                OpenEditorSearch();
                break;
            case DbxAction.FindNext:
                FindInEditor(next: true);
                break;
            case DbxAction.FindPrevious:
                FindInEditor(next: false);
                break;
            case DbxAction.ToggleComment:
                ToggleCommentInEditor();
                break;
            case DbxAction.Cancel:
                CancelQuery();
                break;
            case DbxAction.PreviousQuery:
                Workspace.PreviousTab();
                Refresh();
                break;
            case DbxAction.NextQuery:
                Workspace.NextTab();
                Refresh();
                break;
            case DbxAction.PreviousConnection:
                Workspace.PreviousConnection();
                Refresh();
                break;
            case DbxAction.NextConnection:
                Workspace.NextConnection();
                Refresh();
                break;
            case DbxAction.SwitchPane:
                SwitchPane();
                break;
            case DbxAction.EditConfig:
                EditConfig();
                break;
            case DbxAction.Quit:
                Quit();
                break;
            case DbxAction.OpenQuery:
                ShowOpenQuery();
                break;
            case DbxAction.Save:
                SaveSelectedQuery();
                break;
            case DbxAction.SaveAs:
                SaveAsSelectedQuery();
                break;
            case DbxAction.RefreshSchema:
                RefreshSelectedData();
                break;
            case >= DbxAction.GoToTab1 and <= DbxAction.GoToTab9:
                SelectNumberedTab(action - DbxAction.GoToTab1);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "The command is not handled.");
        }
    }

    // Alt+1 to Alt+9: the tab at the index in the selected connection's tab bar, as the bar numbers it. The command is available only when the
    // connection has that many tabs (see DbxHints.Commands).
    private void SelectNumberedTab(int index)
    {
        Workspace.SelectTab(index);
        Refresh();
    }

    // Ctrl+F4: the selected tab closes. A modified table draft asks before discarding changes. A query tab is confirmed first when
    // it has a running query or changes that are not saved, with Close as the default.
    private void CloseTab()
    {
        if (Workspace.SelectedConnectionTab is { SelectedIndex: >= 0 } connection)
        {
            CloseTab(connection.SelectedIndex);
        }
    }

    private void CloseTab(int index)
    {
        SyncEditors();
        if (Workspace.SelectedConnectionTab is not { } connection || index < 0 || index >= connection.Tabs.Count)
        {
            return;
        }

        if (connection.Tabs[index] is TableDraftTab draft && !CanCloseDrafts([draft])) return;

        if (connection.Tabs[index] is QueryTab query)
        {
            if (HasRunningQuery(query))
            {
                if (Confirm.Choose(_app, "Close query", $"A query is running in '{query.Title}'. Cancel it and close the tab?", "Close", "Keep") != 0)
                {
                    return;
                }
            }
            else if (query.IsModified && Confirm.Choose(_app, "Close query", $"\"{query.Title}\" has changes that are not saved. Close it anyway?", "Close", "Cancel") != 0)
            {
                return;
            }
        }

        List<BuiltInTabView> working = Working([connection.Tabs[index]]);
        if (working.Count > 0)
        {
            if (Confirm.Choose(_app, "Close tab", $"{working[0].RunningWork} Stop it and close the tab?", "Close", "Keep") != 0)
            {
                return;
            }

            StopWorkOf(working);
        }

        Workspace.CloseTab(index);
        Refresh();
    }

    private void ShowTabMenu(TabBarRange range)
    {
        var anchor = _queryBar.ViewportToScreen(new System.Drawing.Point(range.Start, 0));
        PaletteCommand[] items =
        [
            new("Close", () => CloseTab(range.Tab)),
            new("Close others", () => CloseTabs(range.Tab)),
            new("Close all", () => CloseTabs(null)),
        ];
        CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(range.End - range.Start, 1)), items);
    }

    // Close all tabs, or all except the clicked tab, after one confirmation for the affected queries.
    private void CloseTabs(int? retainedIndex)
    {
        SyncEditors();
        if (Workspace.SelectedConnectionTab is not { } connection)
        {
            return;
        }

        var affectedTabs = connection.Tabs.Where((_, index) => index != retainedIndex).ToList();
        if (!CanCloseDrafts(affectedTabs.OfType<TableDraftTab>())) return;
        var affected = affectedTabs.OfType<QueryTab>().ToList();
        int running = affected.Count(HasRunningQuery);
        int modified = affected.Count(query => query.IsModified);
        List<BuiltInTabView> working = Working(affectedTabs);
        if (running > 0 || modified > 0 || working.Count > 0)
        {
            string runningText = running == 1 ? "1 query is running." : $"{running} queries are running.";
            string modifiedText = modified == 1 ? "1 query tab has changes that are not saved." : $"{modified} query tabs have changes that are not saved.";
            string risks = running > 0 && modified > 0 ? $"{runningText} {modifiedText}" : running > 0 ? runningText : modified > 0 ? modifiedText : string.Empty;
            string action = running == 1 ? " Cancel the query and close these tabs?" : running > 1 ? " Cancel the queries and close these tabs?" : " Close these tabs anyway?";
            string question = string.Join(" ", new[] { WorkText(working), risks, action.Trim() }.Where(part => part.Length > 0));
            if (Confirm.Choose(_app, "Close tabs", question, "Close", running > 0 || working.Count > 0 ? "Keep" : "Cancel") != 0)
            {
                return;
            }

            StopWorkOf(working);
        }

        for (int index = connection.Tabs.Count - 1; index >= 0; index--)
        {
            if (index != retainedIndex)
            {
                Workspace.CloseTab(index);
            }
        }

        Refresh();
    }

    private bool CanCloseDrafts(IEnumerable<TableDraftTab> drafts)
    {
        var list = drafts.ToList();
        if (list.Any(draft => draft.Busy))
        {
            ShowMessage("Wait for the table operation to finish before closing.");
            return false;
        }

        return !list.Any(draft => draft.IsModified) ||
            Confirm.Choose(_app, "Discard table draft", "Discard unsaved table drafts?", "Keep", "Discard") == 1;
    }

    // Alt+R: the selected built-in tab loads its data again; with a query tab, or none, the schema of the connection is refreshed.
    private void RefreshSelectedData()
    {
        if (ActiveCatalogOrBuiltIn() is { } view)
        {
            view.RefreshData();
        }
        else
        {
            RefreshSchema();
        }
    }

    // Ctrl+Shift+F4: the selected connection closes with its query tabs; the dialog says how many of them have a running query or changes that are not saved.
    private void CloseConnection()
    {
        SyncEditors();
        ConnectionTab? connection = Workspace.SelectedConnectionTab;
        if (connection is null)
        {
            return;
        }

        if (!CanCloseDrafts(connection.Tabs.OfType<TableDraftTab>())) return;
        int running = connection.QueryTabs.Count(HasRunningQuery);
        int modified = connection.QueryTabs.Count(query => query.IsModified);
        List<BuiltInTabView> working = Working(connection.Tabs);
        if (running > 0 || modified > 0 || working.Count > 0)
        {
            string message = running > 0 || modified > 0
                ? (WorkText(working) + " " + ConnectionCloseMessage(connection.Title, running, modified)).Trim()
                : WorkText(working) + " Close the connection?";
            string[] choices = running > 0 || working.Count > 0 ? ["Close", "Keep"] : ["Close", "Cancel"];
            if (Confirm.Choose(_app, "Close connection", message, choices) != 0)
            {
                return;
            }

            StopWorkOf(working);
        }

        Workspace.CloseConnection();
        Refresh();
    }

    // The question of closing a connection with running queries and modified query tabs: one sentence for each case, as the counts say.
    private static string ConnectionCloseMessage(string title, int running, int modified)
    {
        string runningText = running == 1 ? "1 query" : $"{running} queries";
        string modifiedText = modified == 1 ? "1 query tab" : $"{modified} query tabs";
        if (modified == 0)
        {
            return running == 1
                ? $"{title} has {runningText} running. Cancel it and close the connection?"
                : $"{title} has {runningText} running. Cancel them and close the connection?";
        }

        if (running == 0)
        {
            return $"{title} has {modifiedText} with changes that are not saved. Close the connection anyway?";
        }

        return $"{title} has {runningText} running and {modifiedText} with changes that are not saved. Cancel {(running == 1 ? "it" : "them")} and close the connection anyway?";
    }

    // Ctrl+Q: the window stops. When a query tab is modified or a query is running, the quit is confirmed first, with Quit as the default; the
    // one message says both. After the quit the running queries are cancelled and their sessions closed, for at most five seconds.
    private void Quit()
    {
        SyncEditors();
        if (!CanCloseDrafts(Workspace.ConnectionTabs.SelectMany(c => c.Tabs).OfType<TableDraftTab>())) return;
        int modified = Workspace.ModifiedQueries.Count;
        int running = RunningQueries().Count;
        List<BuiltInTabView> working = Working(Workspace.ConnectionTabs.SelectMany(connection => connection.Tabs));
        if (modified > 0 || running > 0 || working.Count > 0)
        {
            var parts = new List<string>();
            if (working.Count > 0)
            {
                parts.Add(WorkText(working));
            }

            if (modified > 0)
            {
                parts.Add($"{modified} {(modified == 1 ? "query tab has" : "query tabs have")} changes that are not saved.");
            }

            if (running > 0)
            {
                parts.Add($"{running} {(running == 1 ? "query is" : "queries are")} running and will be cancelled.");
            }

            if (Confirm.Choose(_app, "Quit", string.Join(" ", parts) + " Quit anyway?", "Quit", "Cancel") != 0)
            {
                return;
            }

            StopWorkOf(working);
        }

        QuitRequested = true;
        CancelSchemaLoads();
        WaitForRunsToClose(TimeSpan.FromSeconds(5));
        _app.RequestStop(this);
    }

    // Ctrl+Space from the palette, or with no editor focused: the shown editor takes the focus and opens the completion in committing mode. With the
    // editor focused the key itself reaches the editor, which does the same.
    private void CompleteInEditor()
    {
        if (_shown is not { } editor)
        {
            return;
        }

        editor.SetFocus();
        editor.OpenCompletion();
    }

    // Whether a command is one of the search commands, which the editor or the results pane takes by its focus.
    private static bool IsSearchAction(DbxAction action) => action is DbxAction.Find or DbxAction.FindNext or DbxAction.FindPrevious;

    // Ctrl+F in the query editor: the search of its text opens with its field focused. The completion popup closes first, and the grid's search closes
    // as the bars are never open together (see ShowTextSearchBar).
    private void OpenEditorSearch()
    {
        _shown?.CloseCompletion();
        _textSearch.Open(focusBar: true);
    }

    // F3 and Shift+F3 in the query editor: the next or previous match of its text's search. A closed bar with a last query reopens without the focus.
    private void FindInEditor(bool next)
    {
        _shown?.CloseCompletion();
        _textSearch.Find(next);
    }

    // Ctrl+K from the palette, or with the editor not focused: the shown editor takes the focus and toggles its lines. With the editor focused the
    // editor takes the key itself (QueryEditor.OnKeyDown), so this runs only for the other way in.
    private void ToggleCommentInEditor()
    {
        if (_shown is not { } editor)
        {
            return;
        }

        editor.SetFocus();
        editor.ToggleComment();
    }

    // F6: from the results to the editor, and from the editor (or anywhere else) to the results.
    private void SwitchPane()
    {
        if (_results.HasFocus)
        {
            _shown?.SetFocus();
        }
        else
        {
            _results.SetFocus();
        }
    }

    // Startup with no connection in the configuration: the add dialog. A saved connection is tested as Enter tests it in the connections dialog: a
    // success opens it. A failure or a cancel shows the connections dialog with the connection selected and the outcome in its status row.
    private void AddFirstConnection()
    {
        ConnectionEditResult? saved = ConnectionEditDialog.Ask(_app, Config, null, _testers(Config));
        if (saved is null)
        {
            return;
        }

        ReplaceConfig(saved.Config);

        // The password typed for a connection that is saved without it is held for this session: the prompt is skipped when it is given.
        ConnectionSpec stored = saved.Config.Connections.First(connection => connection.Name == saved.Name) with { Password = saved.Password };
        ConnectionSpec? spec = PasswordPrompt.Prepare(_app, stored);
        if (spec is null)
        {
            // The configuration had no connections, so the saved one is the first row.
            ShowConnections(initialSelection: 0, initialStatus: ConnectionsDialog.OutcomeText(ConnectingOutcome.Cancelled));
            return;
        }

        IConnectionTester tester = _testers(saved.Config);
        ConnectingOutcome outcome = ConnectingDialog.Run(_app, spec.Name, token => tester.TestAsync(spec, token));
        if (outcome.Result is not null)
        {
            OpenConnection(spec);
            return;
        }

        // The configuration had no connections, so the saved one is the first row. A typed password goes with it after a cancel, so Enter there does
        // not ask again; after a failure it is dropped, since it may be the reason.
        ShowConnections(initialSelection: 0, initialStatus: ConnectionsDialog.OutcomeText(outcome), typed: outcome.IsCancelled ? spec : null);
    }

    // Ctrl+O and the palette: the connections dialog. A connection it returns is opened as a new tab; a saved change replaces the window's config,
    // and the open tabs keep the specs they were opened with. The dialog starts with the given row selected and the given status text, and with
    // the password typed for a connection before it, if any.
    private void ShowConnections(int initialSelection = 0, string? initialStatus = null, ConnectionSpec? typed = null)
    {
        var dialog = new ConnectionsDialog(_app, Config, _testers, initialSelection, initialStatus, typed);
        dialog.ConfigChanged += ReplaceConfig;

        ConnectionSpec? spec;
        using (dialog)
        {
            _app.Run(dialog);
            spec = dialog.Result;
        }

        if (spec is not null)
        {
            OpenConnection(spec);
        }
        else
        {
            Refresh();
        }
    }

    // A click on the selector: the menu of the open connections under it, the selected one marked with a dot, and the connections dialog last, with
    // the key that opens it in the menu's help text (as the hints name it). A choice selects the connection and refreshes the window.
    private void ShowConnectionMenu()
    {
        var items = new List<PaletteCommand>();
        for (int index = 0; index < Workspace.ConnectionTabs.Count; index++)
        {
            int connection = index;
            string mark = index == Workspace.SelectedConnection ? "●" : " ";
            string text = $"{mark} {Workspace.ConnectionTabs[index].Title}";
            items.Add(new PaletteCommand(text, () =>
            {
                Workspace.SelectConnection(connection);
                Refresh();
            }));
        }

        items.Add(new PaletteCommand("Open connection…", () => ShowConnections(), "^O"));
        var anchor = _selector.ViewportToScreen(new System.Drawing.Point(0, _selector.Viewport.Height - 1));
        CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), items);
    }

    // F4: the config file opens in cfgedit. A missing file is created first (as an empty config), so that it can be edited. After a save it is loaded
    // again; a load that fails leaves the window as it is and shows the message.
    private void EditConfig()
    {
        string path = Config.Path;
        try
        {
            _ = new DbxConfigEditor(path).CreateIfMissing();
        }
        catch (DbxException ex)
        {
            ShowMessage(ex.Message);
            return;
        }

        HostedEditResult result;
        try
        {
            result = _editFile(_app, path, _editOptions);
        }
        catch (CfgeditException ex)
        {
            ShowMessage(ex.Message);
            return;
        }

        if (!result.Saved)
        {
            return;
        }

        (DbxConfig? config, string? error) = _reload(path);
        if (error is not null)
        {
            ShowMessage(error);
            return;
        }

        if (config is not null)
        {
            ReplaceConfig(config);
        }

        RefreshHints();
    }

    // A configuration that was saved or loaded again: the window shows it, and the runners of new query tabs are made for it. The open tabs keep
    // the runners they have, and so the connections they opened.
    private void ReplaceConfig(DbxConfig config)
    {
        Config = config;
        _runnerFactory = _runnerFactories(config);
        _schemaLoader = _schemaLoaders(config);
        _catalogLoader = _catalogLoaders(config);
        _activityLoader = _activityLoaders(config);
        _transactionLogLoader = _transactionLogLoaders(config);
    }

    // The file loader for a config after a save: the config, or the message of the error.
    private static (DbxConfig? Value, string? Error) LoadConfig(string path)
    {
        try
        {
            return (DbxConfigFile.Load(path), null);
        }
        catch (DbxConfigException ex)
        {
            return (null, ex.Message);
        }
    }

    // Brings each query tab's text up to its editor's text. The editors keep it in step as they change, so this is a safeguard before a
    // decision that depends on it.
    private void SyncEditors()
    {
        foreach ((QueryTab query, QueryEditor editor) in _editors)
        {
            query.Text = editor.Text;
        }
    }

    // Brings the views in line with the workspace: one editor per query tab and one view per built-in tab (created and removed as the tabs are),
    // the selected one shown, the tab rows, the empty states and the hints. A newly shown editor or view takes the focus.
    private void Refresh()
    {
        // The text search belongs to the shown editor: another query tab, connection or built-in tab closes it, before the editors are disposed.
        if (!ReferenceEquals(_shown, Workspace.SelectedQueryTab is { } selectedQuery ? _editors.GetValueOrDefault(selectedQuery) : null))
        {
            _textSearch.Close();
        }

        List<QueryTab> queries = Workspace.ConnectionTabs.SelectMany(connection => connection.QueryTabs).ToList();
        foreach (QueryTab gone in _editors.Keys.Where(query => !queries.Contains(query)).ToList())
        {
            QueryEditor editor = _editors[gone];
            _editors.Remove(gone);
            _editorArea.Remove(editor);
            editor.Dispose();
        }

        // A closed query tab's run is cancelled and its session closed off the UI thread; its late callbacks find no run and are dropped.
        foreach (QueryTab gone in _runs.Keys.Where(query => !queries.Contains(query)).ToList())
        {
            _ = CloseRun(_runs[gone]);
            _runs.Remove(gone);
        }

        // A closed connection tab's schema loads are cancelled and its state dropped, as a closed query tab's run is.
        DropGoneSchemas();

        // A closed built-in tab's view is shut down (its loads are cancelled), then removed and disposed.
        List<BuiltInTab> builtIns = Workspace.ConnectionTabs.SelectMany(connection => connection.Tabs.OfType<BuiltInTab>()).ToList();
        foreach (BuiltInTab gone in _builtInViews.Keys.Where(tab => !builtIns.Contains(tab)).ToList())
        {
            BuiltInTabView view = _builtInViews[gone];
            _builtInViews.Remove(gone);
            view.Shutdown();
            _builtIns.Remove(view);
            if (view.FindBar is { } findBar)
            {
                _hints.Unfollow(findBar);
            }

            view.Dispose();
        }

        foreach (ConnectionTab connection in Workspace.ConnectionTabs)
        {
            foreach (QueryTab query in connection.QueryTabs.Where(query => !_editors.ContainsKey(query)))
            {
                AddEditor(query, connection);
            }

            foreach (BuiltInTab tab in connection.Tabs.OfType<BuiltInTab>().Where(tab => !_builtInViews.ContainsKey(tab)))
            {
                AddBuiltInView(tab, connection);
            }
        }

        QueryTab? selected = Workspace.SelectedQueryTab;
        BuiltInTab? selectedBuiltIn = Workspace.SelectedBuiltInTab;
        QueryEditor? shown = null;
        foreach ((QueryTab query, QueryEditor editor) in _editors)
        {
            bool visible = ReferenceEquals(query, selected);
            editor.Visible = visible;
            if (visible)
            {
                shown = editor;
            }
        }

        BuiltInTabView? builtInShown = null;
        foreach ((BuiltInTab tab, BuiltInTabView view) in _builtInViews)
        {
            bool visible = ReferenceEquals(tab, selectedBuiltIn);
            view.Visible = visible;
            if (visible)
            {
                builtInShown = view;
            }
        }

        bool connected = Workspace.SelectedConnectionTab is not null;
        _panes.Visible = connected && selectedBuiltIn is null;
        _builtIns.Visible = selectedBuiltIn is not null;
        _noConnection.Visible = !connected;
        _noQuery.Visible = connected && selected is null;

        // Without a connection, or with a built-in tab (which has no grid), there is no grid to search: an open search closes, so that its bar
        // does not stay over the window.
        if (!connected || selectedBuiltIn is not null)
        {
            _search.Close();
        }

        // A newly shown editor or built-in view takes the focus.
        if (!ReferenceEquals(builtInShown, _shownBuiltIn))
        {
            _shownBuiltIn = builtInShown;
            builtInShown?.SetFocus();
        }

        if (!ReferenceEquals(shown, _shown))
        {
            _shown = shown;
            shown?.SetFocus();
        }

        ConnectionTab? selectedConnection = Workspace.SelectedConnectionTab;
        _selector.Show(selectedConnection?.Title, selectedConnection?.Tabs.Any(tab => tab.IsModified) ?? false);
        _queryBar.Show(
            selectedConnection?.Tabs.Select(tab => new TabBarItem(tab.Title, tab.IsModified)).ToList() ?? [],
            selectedConnection?.SelectedIndex ?? -1);

        RefreshResults();
        RefreshHints();
    }

    // Shows the hints of the state, or the message in their place. With a built-in tab selected, its view's hints come first.
    private void RefreshHints()
    {
        if (_message is { } message)
        {
            _hints.Show(message, message: true, DbxHints.Right.Text);
            return;
        }

        Hint left = DbxHints.Left(State());
        _hints.Show(ActiveCatalogOrBuiltIn()?.Hints is { } viewHints ? KeyHints.Join(viewHints, left) : left, DbxHints.Right);
    }

    // The palette's commands: the selected built-in tab's view's first, then the window's available ones.
    private IReadOnlyList<PaletteCommand> WindowPaletteCommands()
    {
        var commands = new List<PaletteCommand>();
        if (ActiveCatalogOrBuiltIn() is { } view)
        {
            commands.AddRange(view.PaletteCommands);
        }

        if (Workspace.SelectedQueryTab is not null && _results.ShownSet is not null)
            commands.Add(new PaletteCommand("New table from result", OpenResultDraft, "Ctrl+;"));

        // A window command whose key the view's commands already list is left out: the view names what the key does in the tab (Alt+R is the
        // tab's Refresh there, not Refresh schema).
        commands.AddRange(DbxHints.PaletteCommands(State()).Where(command => !commands.Any(own => own.Key == command.Key)));
        return commands;
    }

    // The selected built-in tab or the focused Definitions outline.
    private BuiltInTabView? ActiveCatalogOrBuiltIn() =>
        Workspace.SelectedBuiltInTab is { } tab && _builtInViews.TryGetValue(tab, out BuiltInTabView? view) ? view :
        _results.HasFocus ? _results.Definitions : null;

    // The state the commands depend on: the workspace, whether the selected query tab runs a query, whether the results pane has the focus, and
    // whether it shows a result set.
    private CommandState State() => CommandState.Of(Workspace, RunningSelected, _results.HasFocus, _results.ShownSet is not null);

    // The editor of a query tab: a multi-line text box with word wrap off (the editor's wrap is quadratic, and a hidden editor needs none),
    // highlighted for the SQL dialect of its connection's provider (none when the provider has no dialect), with the completion of that dialect
    // (none without one), whose content changes keep the query tab's text in step. The completion's popup is a view of this window. The
    // completion reads the schema of the tab's connection and asks the window for the columns its statement needs.
    private void AddEditor(QueryTab query, ConnectionTab connection)
    {
        var editor = new QueryEditor(
            SqlVocabulary.For(connection.Spec.ProviderInfo.Dialect),
            () => connection.Spec.Variables.Select(pair => pair.Key).ToList(),
            this,
            () => SchemaInfoOf(connection),
            objects => RequestColumns(connection, objects),
            offset => ShowDefinition(offset))
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            WordWrap = false,
            Visible = false,
            Text = query.Text,
            HighlightingDefinition = SqlHighlighting.For(connection.Spec.ProviderInfo),
        };
        editor.ContentChanged += (_, _) =>
        {
            query.Text = editor.Text;
            Refresh();
        };
        _editorArea.Add(editor);
        _editors[query] = editor;
    }

    // The view of a built-in tab, made from the definition of its kind for the connection's provider. The view is hidden until its tab is
    // selected. A tab is opened only from the definitions of its connection's provider, so the definition is there.
    private void AddBuiltInView(BuiltInTab tab, ConnectionTab connection)
    {
        BuiltInTabView view = tab is TableDraftTab draft
            ? new TableDesignerView(TabContext(connection), draft, Refresh, () =>
            {
                if (Workspace.SelectedConnectionTab == connection) RefreshSchema();
                foreach (var entry in _builtInViews)
                    if (connection.Tabs.Contains(entry.Key) && entry.Key.Kind == BuiltInTabs.TablesAndViews)
                        entry.Value.RefreshData();
            })
            : _builtInTabs(connection.Spec.ProviderInfo).First(candidate => candidate.Kind == tab.Kind).Create(TabContext(connection));
        view.X = 0;
        view.Y = 0;
        view.Width = Dim.Fill();
        view.Height = Dim.Fill();
        view.Visible = false;
        _builtIns.Add(view);
        _builtInViews[tab] = view;
        if (view.FindBar is { } findBar)
        {
            _hints.Follow(findBar);
        }
    }

    private BuiltInTabContext TabContext(ConnectionTab connection) => new(
        _app,
        connection,
        _catalogLoader,
        CopyText,
        ShowMessage,
        OpenGeneratedQuery,
        _activityLoader,
        _transactionLogLoader,
        session => FindSessionTab(connection, session),
        GoToTab,
        OpenerFor(Config),
        draft =>
        {
            if (Workspace.SelectedConnectionTab == connection && Workspace.OpenDraft(draft) is not null)
                Refresh();
        },
        () => connection.Tabs.OfType<BuiltInTab>()
            .Select(tab => _builtInViews.GetValueOrDefault(tab))
            .OfType<TablesAndViewsView>()
            .SelectMany(view => view.LoadedTables()).ToArray());

    // A built-in tab's request for a query tab with generated text: the tab opens after the selected one, unmodified, and the editor shows it
    // with the focus, as a new query does.
    private void OpenGeneratedQuery(string title, string text)
    {
        if (Workspace.OpenText(title, text) is null)
        {
            return;
        }

        Refresh();
    }

    // The query tab that runs a server session, for the Sessions tab of a connection: a query tab of any connection tab of the window on the
    // same server (see ActivityServers.SameServer), whose runner holds the session. A tab that has not run has no session. Null when none does.
    private TabOwner? FindSessionTab(ConnectionTab from, int sessionId)
    {
        foreach (ConnectionTab connection in Workspace.ConnectionTabs)
        {
            if (!ActivityServers.SameServer(connection.Spec, from.Spec))
            {
                continue;
            }

            foreach (QueryTab query in connection.QueryTabs)
            {
                if (_runs.TryGetValue(query, out QueryRun? run) && run.Runner?.ServerSessionId == sessionId)
                {
                    return new TabOwner(connection, query);
                }
            }
        }

        return null;
    }

    // Selects the connection and the query tab of an owner, and gives the tab's editor the focus. A tab that is no longer open is left alone.
    private void GoToTab(TabOwner owner)
    {
        int connection = Workspace.ConnectionTabs.ToList().IndexOf(owner.Connection);
        int tab = owner.Connection.Tabs.ToList().IndexOf(owner.Tab);
        if (connection < 0 || tab < 0)
        {
            return;
        }

        Workspace.SelectConnection(connection);
        Workspace.SelectTab(tab);
        Refresh();
        EditorFor(owner.Tab)?.SetFocus();
    }
}
