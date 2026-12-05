using Cfgedit.Core;
using Cfgedit.Tui;
using Dbx.Core;
using Dbx.Core.Config;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tui;

/// <summary>
/// The borderless main window. The first row holds the connection tabs and the second the query tabs of the selected connection. Below them
/// is the editor, one <see cref="TextArea"/> per query tab with only the selected one visible, then the results pane; the key hints are on the
/// last row. Without a connection the rows below the tabs show <c>No connection open.</c>; with a connection and no query tab, the editor shows
/// <c>No query open.</c>. The window handles the application keys (see <see cref="DbxHints"/>) before the focused view gets them, so they
/// work from the editor too.
/// </summary>
/// <remarks>
/// The text of each query tab is kept in sync with its editor: the editor's content changes set <see cref="QueryTab.Text"/>. A message (for
/// example a config that does not load) replaces the left part of the hints row until the next key. F4 edits the config file in cfgedit and,
/// after a save, loads it again: the open tabs stay as they are.
/// </remarks>
internal sealed class MainWindow : Window
{
    /// <summary>The rows of the connection tabs and the query tabs, at the top of the window.</summary>
    private const int TabRows = 2;

    private readonly IApplication _app;
    private readonly Func<IApplication, string, HostedEditorOptions, HostedEditResult> _editFile;
    private readonly Func<string, (DbxConfig? Value, string? Error)> _reload;
    private readonly Func<DbxConfig, IConnectionTester> _testers;
    private readonly HostedEditorOptions _editOptions;
    private readonly TabBar _connectionBar = new();
    private readonly TabBar _queryBar = new();
    private readonly View _panes = new();
    private readonly View _editorArea = new();
    private readonly ResultsDivider _divider = new();
    private readonly ResultsPlaceholder _results = new();
    private readonly CenteredText _noConnection = new("No connection open. Ctrl+O opens one.");
    private readonly CenteredText _noQuery = new("No query open. Ctrl+N opens one.");
    private readonly HintsLine _hints = new();
    private readonly Dictionary<QueryTab, TextArea> _editors = new();
    private TextArea? _shown;
    private string? _message;
    private bool _startupShown;

    /// <summary>Creates the window for a configuration. No connection is open yet.</summary>
    /// <param name="app">The running application: the dialogs and the palette run on it.</param>
    /// <param name="config">The configuration the window was opened with.</param>
    /// <param name="editFile">Edits a file in cfgedit (F4), or null for <see cref="HostedEditor.Edit"/>. Tests pass their own.</param>
    /// <param name="reload">Loads the config file again after a save: the config, or the message when it does not load. Null for the file loader.</param>
    /// <param name="testers">Makes the tester of a configuration for the connections dialog, each time it is shown. Null for <see cref="ConnectionTester"/>.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public MainWindow(
        IApplication app,
        DbxConfig config,
        Func<IApplication, string, HostedEditorOptions, HostedEditResult>? editFile = null,
        Func<string, (DbxConfig? Value, string? Error)>? reload = null,
        Func<DbxConfig, IConnectionTester>? testers = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(config);

        _app = app;
        Config = config;
        _editFile = editFile ?? HostedEditor.Edit;
        _reload = reload ?? LoadConfig;
        _testers = testers ?? (configuration => new ConnectionTester(configuration));
        _editOptions = new HostedEditorOptions("dbx", new Uri(DbxConfig.SchemaUri), [new DbxConfigCheck()]);

        // No outer frame: the tabs, the panes and the hints fill the whole window.
        BorderStyle = LineStyle.None;

        _connectionBar.X = 0;
        _connectionBar.Y = 0;
        _connectionBar.Width = Dim.Fill();
        _connectionBar.Height = 1;
        _connectionBar.TabSelected += index =>
        {
            Workspace.SelectConnection(index);
            Refresh();
        };
        Add(_connectionBar);

        _queryBar.X = 0;
        _queryBar.Y = 1;
        _queryBar.Width = Dim.Fill();
        _queryBar.Height = 1;
        _queryBar.TabSelected += index =>
        {
            Workspace.SelectQuery(index);
            Refresh();
        };
        Add(_queryBar);

        // The panes fill the rows between the tab rows and the hints. The editor gets EditorRows of them; the divider and the results take the rest.
        // A view can take the focus only when its SuperView can, so the two containers between the window and the editors and the results pane
        // are focusable too; they take no focus of their own.
        _panes.CanFocus = true;
        _editorArea.CanFocus = true;
        _panes.X = 0;
        _panes.Y = TabRows;
        _panes.Width = Dim.Fill();
        _panes.Height = Dim.Fill(1);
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

        _hints.X = 0;
        _hints.Y = Pos.AnchorEnd(1);
        _hints.Width = Dim.Fill();
        _hints.Height = 1;
        Add(_hints);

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
    internal TextArea? EditorFor(QueryTab query) => _editors.GetValueOrDefault(query);

    /// <summary>The message shown in place of the hints, or null.</summary>
    internal string? Message => _message;

    /// <summary>The results pane, which F6 moves the focus to.</summary>
    internal View ResultsPane => _results;

    /// <summary>
    /// Opens a connection as a new connection tab, selects it and shows its first query tab. The next step's connections dialog calls this.
    /// </summary>
    /// <param name="spec">The connection to open.</param>
    /// <returns>The new connection tab.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spec"/> is <c>null</c>.</exception>
    public ConnectionTab OpenConnection(ConnectionSpec spec)
    {
        ConnectionTab tab = Workspace.OpenConnection(spec);
        Refresh();
        return tab;
    }

    /// <summary>
    /// At startup: shows the connections dialog once, when no connection is open. Called on the UI thread once the window runs. Later calls do nothing.
    /// </summary>
    public void OpenConnectionsAtStartup()
    {
        if (_startupShown || Workspace.ConnectionTabs.Count > 0)
        {
            return;
        }

        _startupShown = true;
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

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (_message is not null)
        {
            _message = null;
            RefreshHints();
        }

        if (key == CommandPalette.OpenKey)
        {
            CommandPalette.Show(_app, DbxHints.PaletteCommands(CommandState.Of(Workspace)));
            return true;
        }

        DbxCommand? command = DbxHints.Find(key);
        if (command is null)
        {
            return base.OnKeyDown(key);
        }

        // A key whose command is not available does nothing; it is still taken, so that it does not reach the editor.
        if (command.Available(CommandState.Of(Workspace)))
        {
            Run(command.Action);
        }

        return true;
    }

    // Performs a command. The views are refreshed after each change of the workspace.
    private void Run(DbxAction action)
    {
        switch (action)
        {
            case DbxAction.Connections:
                ShowConnections();
                break;
            case DbxAction.NewQuery:
                Workspace.NewQuery();
                Refresh();
                break;
            case DbxAction.CloseQuery:
                CloseQuery();
                break;
            case DbxAction.CloseConnection:
                CloseConnection();
                break;
            case DbxAction.PreviousQuery:
                Workspace.PreviousQuery();
                Refresh();
                break;
            case DbxAction.NextQuery:
                Workspace.NextQuery();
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
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "The command is not handled.");
        }
    }

    // Ctrl+W: the selected query tab closes; a modified one is confirmed first, with Close as the default.
    private void CloseQuery()
    {
        SyncEditors();
        QueryTab? query = Workspace.SelectedQueryTab;
        if (query is null)
        {
            return;
        }

        if (query.IsModified && Confirm.Choose(_app, "Close query", $"\"{query.Title}\" has changes that are not saved. Close it anyway?", "Close", "Cancel") != 0)
        {
            return;
        }

        Workspace.CloseQuery();
        Refresh();
    }

    // Alt+W: the selected connection closes with its query tabs; when any of them is modified, the dialog says how many.
    private void CloseConnection()
    {
        SyncEditors();
        ConnectionTab? connection = Workspace.SelectedConnectionTab;
        if (connection is null)
        {
            return;
        }

        int modified = connection.QueryTabs.Count(query => query.IsModified);
        if (modified > 0)
        {
            string message = $"{connection.Title} has {modified} {(modified == 1 ? "query tab" : "query tabs")} with changes that are not saved. Close the connection anyway?";
            if (Confirm.Choose(_app, "Close connection", message, "Close", "Cancel") != 0)
            {
                return;
            }
        }

        Workspace.CloseConnection();
        Refresh();
    }

    // Ctrl+Q: the window stops; when a query tab is modified, the quit is confirmed first, with Quit as the default.
    private void Quit()
    {
        SyncEditors();
        int modified = Workspace.ModifiedQueries.Count;
        if (modified > 0)
        {
            string message = $"{modified} {(modified == 1 ? "query tab has" : "query tabs have")} changes that are not saved. Quit anyway?";
            if (Confirm.Choose(_app, "Quit", message, "Quit", "Cancel") != 0)
            {
                return;
            }
        }

        QuitRequested = true;
        _app.RequestStop(this);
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

    // Ctrl+O and the palette: the connections dialog. A connection it returns is opened as a new tab; a saved change replaces the window's config,
    // and the open tabs keep the specs they were opened with.
    private void ShowConnections()
    {
        var dialog = new ConnectionsDialog(_app, Config, _testers);
        dialog.ConfigChanged += config => Config = config;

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
            Config = config;
        }

        RefreshHints();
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
        foreach ((QueryTab query, TextArea editor) in _editors)
        {
            query.Text = editor.Text;
        }
    }

    // Brings the views in line with the workspace: one editor per query tab (created and removed as the tabs are), the selected one shown,
    // the tab rows, the empty states and the hints. A newly shown editor takes the focus.
    private void Refresh()
    {
        List<QueryTab> queries = Workspace.ConnectionTabs.SelectMany(connection => connection.QueryTabs).ToList();
        foreach (QueryTab gone in _editors.Keys.Where(query => !queries.Contains(query)).ToList())
        {
            TextArea editor = _editors[gone];
            _editors.Remove(gone);
            _editorArea.Remove(editor);
            editor.Dispose();
        }

        foreach (QueryTab query in queries.Where(query => !_editors.ContainsKey(query)))
        {
            AddEditor(query);
        }

        QueryTab? selected = Workspace.SelectedQueryTab;
        TextArea? shown = null;
        foreach ((QueryTab query, TextArea editor) in _editors)
        {
            bool visible = ReferenceEquals(query, selected);
            editor.Visible = visible;
            if (visible)
            {
                shown = editor;
            }
        }

        bool connected = Workspace.SelectedConnectionTab is not null;
        _panes.Visible = connected;
        _noConnection.Visible = !connected;
        _noQuery.Visible = connected && selected is null;

        if (!ReferenceEquals(shown, _shown))
        {
            _shown = shown;
            shown?.SetFocus();
        }

        _connectionBar.Show(
            Workspace.ConnectionTabs.Select(connection => new TabBarItem(connection.Title, connection.QueryTabs.Any(query => query.IsModified))).ToList(),
            Workspace.SelectedConnection);
        ConnectionTab? selectedConnection = Workspace.SelectedConnectionTab;
        _queryBar.Show(
            selectedConnection?.QueryTabs.Select(query => new TabBarItem(query.Title, query.IsModified)).ToList() ?? [],
            selectedConnection?.SelectedQuery ?? -1);

        RefreshHints();
    }

    // Shows the hints of the state, or the message in their place.
    private void RefreshHints()
    {
        if (_message is { } message)
        {
            _hints.Show(message, message: true, DbxHints.Right.Text);
            return;
        }

        _hints.Show(DbxHints.Left(CommandState.Of(Workspace)), DbxHints.Right);
    }

    // The editor of a query tab: a multi-line text box with word wrap off (the editor's wrap is quadratic, and a hidden editor needs none),
    // whose content changes keep the query tab's text in step.
    private void AddEditor(QueryTab query)
    {
        var editor = new TextArea
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(),
            WordWrap = false,
            Visible = false,
            Text = query.Text,
        };
        editor.ContentChanged += (_, _) =>
        {
            query.Text = editor.Text;
            Refresh();
        };
        _editorArea.Add(editor);
        _editors[query] = editor;
    }
}
