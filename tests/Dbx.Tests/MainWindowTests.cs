using System.Runtime.ExceptionServices;
using System.Text;
using Cfgedit.Tui;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The main window at 80 by 24 with the fake driver: the rows as drawn, the empty states, each key and its effect, the clicks on the tabs and
/// the hints, the confirmations (answered by <see cref="DialogWatch"/>), the palette, and F4 with fake editors.
/// </summary>
[Collection("Terminal GUI")]
public sealed class MainWindowTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    // The hints row and the first and last rows of the editor and results panes at this size: the top row, the rule, then the editor's 8 rows
    // and the divider.
    private const int HintsRow = Height - 1;
    private const int DividerRow = 10;
    private const int ResultsRow = 11;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly List<string> _edited = [];
    private readonly List<string> _reloaded = [];
    private HostedEditResult _editResult = new(false);
    private (DbxConfig? Value, string? Error) _reloadResult;
    private readonly MainWindow _window;
    private readonly FakeConnectionTester _tester = new();
    private readonly List<CountingTabView> _views = [];

    // Whether the provider of the window offers the test's Tables and views tab. Off by default, so that a connection opens with Query 1; a test
    // that needs the tab turns it on before it opens a connection, or before the Open list is shown.
    private bool _offersTestTab;
    private bool _disposed;

    public MainWindowTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "dbx.json");
        File.WriteAllText(_path, "{}");

        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        DbxConfig config = ConfigFixtures.At(_path, "alpha", "beta");
        _reloadResult = (config, null);
        _window = new MainWindow(
            _app,
            config,
            EditFile,
            Reload,
            _ => _tester,
            schemas: _ => new FakeSchemaLoader(),
            builtInTabs: _ => _offersTestTab ? [new BuiltInTabDefinition(BuiltInTabs.TablesAndViews, "A test tab.", CreateView)] : []);
    }

    [Fact]
    public void Terminal_mouse_click_dismisses_command_palette()
    {
        bool injected = false, timedOut = false, dismissed = false;
        Run(() =>
        {
            _app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (_app.TopRunnableView is not CommandPaletteDialog) return true;
                var injector = _app.GetInputInjector();
                var options = new InputInjectionOptions { Mode = InputInjectionMode.Pipeline };
                var point = new System.Drawing.Point(Width - 1, Height - 1);
                injector.InjectMouse(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = point }, options);
                injector.InjectMouse(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = point }, options);
                injected = true;
                return false;
            });
            _app.AddTimeout(TimeSpan.FromSeconds(2), () => { timedOut = true; Press(Key.Esc); return false; });
            Press(CommandPalette.OpenKey);
            dismissed = ReferenceEquals(_app.TopRunnableView, _window);
        });
        Assert.True(injected);
        Assert.False(timedOut);
        Assert.True(dismissed);
    }

    [Fact]
    public void Outside_click_dismisses_command_palette_and_keeps_window_open()
    {
        bool dismissed = false, clicked = false, timedOut = false;
        Run(() =>
        {
            _app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (_app.TopRunnableView is not CommandPaletteDialog) return true;
                foreach (var flag in new[] { MouseFlags.LeftButtonPressed, MouseFlags.LeftButtonReleased, MouseFlags.LeftButtonClicked })
                {
                    var mouse = new Mouse { Flags = flag, ScreenPosition = new System.Drawing.Point(Width - 1, Height - 1) };
                    _app.Mouse.RaiseMouseEvent(mouse);
                    Assert.True(mouse.Handled);
                }
                clicked = true;
                return false;
            });
            _app.AddTimeout(TimeSpan.FromSeconds(2), () => { timedOut = true; Press(Key.Esc); return false; });
            Press(CommandPalette.OpenKey);
            dismissed = ReferenceEquals(_app.TopRunnableView, _window);
        });
        Assert.True(clicked);
        Assert.False(timedOut);
        Assert.True(dismissed);
    }

    [Fact]
    public void With_no_connection_the_top_row_is_empty_and_the_centred_text_is_in_the_area_below_it()
    {
        TerminalScreen screen = Run()[0];

        Assert.Equal(string.Empty, screen.Text(0));
        int row = screen.RowOf("No connection open. Ctrl+O opens one.");
        Assert.InRange(row, 2, Height - 2);
        string text = screen.Text(row);
        Assert.Equal((Width - "No connection open. Ctrl+O opens one.".Length) / 2, text.IndexOf("No connection", StringComparison.Ordinal));
        Assert.DoesNotContain("Results", string.Concat(Enumerable.Range(0, Height).Select(screen.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void With_no_connection_the_hints_row_shows_only_connections_and_config_and_the_right_part()
    {
        TerminalScreen screen = Run()[0];

        string hints = screen.Text(HintsRow);
        Assert.Equal("^O Connect", hints.Substring(0, "^O Connect".Length));
        Assert.Equal(HintColors.Dark.Key, screen.Cells[HintsRow][0].Attribute.Foreground);
        Assert.Equal(HintColors.Dark.Text, screen.Cells[HintsRow][3].Attribute.Foreground);
        Assert.DoesNotContain("F4 Config", hints, StringComparison.Ordinal);
        Assert.EndsWith("^P Commands  ^Q Quit", hints, StringComparison.Ordinal);
    }

    [Fact]
    public void With_a_connection_the_tab_rows_list_the_tabs_and_the_divider_and_results_rows_are_drawn()
    {
        List<TerminalScreen> screens = Run(() => _window.OpenConnection(WorkspaceTests.Spec("alpha")));

        TerminalScreen screen = screens[^1];
        Assert.Equal(" alpha ▾ ┃ Query 1 │", screen.Text(0));
        Assert.Equal(" Results " + new string('─', Width - " Results ".Length), screen.Text(DividerRow));
        Assert.Equal("No results yet.", screen.Text(ResultsRow));
        Assert.StartsWith("^O Connect  ^N New  Alt+T Open  F5 Run", screen.Text(HintsRow), StringComparison.Ordinal);
        Assert.EndsWith("^P Commands  ^Q Quit", screen.Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void With_two_connections_the_top_row_shows_only_the_selected_one_and_its_query_tabs()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")));

        Assert.Equal(" beta ▾ ┃ Query 1 │", screens[^1].Text(0));
    }

    [Fact]
    public void A_connection_with_no_query_says_how_to_open_one_in_the_editor_pane_and_shows_the_hints_without_close()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.F4.WithCtrl));

        TerminalScreen screen = screens[^1];
        Assert.Equal(" alpha ▾ ┃", screen.Text(0));
        int row = screen.RowOf("No query open. Ctrl+N opens one.");
        Assert.InRange(row, 2, DividerRow - 1);
        Assert.StartsWith("^O Connect  ^N New", screen.Text(HintsRow), StringComparison.Ordinal);
        Assert.DoesNotContain("Queries", screen.Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_typed_in_a_query_is_shown_in_the_editor_pane_and_the_tab_is_starred_while_it_is_modified()
    {
        QueryTab? query = null;
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () =>
            {
                query = _window.Workspace.SelectedQueryTab!;
                _window.EditorFor(query)!.Text = "select 1";
            });

        TerminalScreen screen = screens[^1];
        Assert.Equal("select 1", screen.Text(2));
        Assert.Equal(" alpha* ▾ ┃ Query 1* │", screen.Text(0));
        Assert.Equal("select 1", query!.Text);
        Assert.True(query.IsModified);
    }

    [Fact]
    public void Every_editor_has_word_wrap_off()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl));

        foreach (QueryTab query in _window.Workspace.ConnectionTabs.SelectMany(connection => connection.QueryTabs))
        {
            Assert.False(_window.EditorFor(query)!.WordWrap);
        }
    }

    [Fact]
    public void A_SQL_Server_query_editor_is_highlighted_as_SQL_Server_and_a_PostgreSQL_one_as_PostgreSQL()
    {
        var sqlServer = new ConnectionSpec("sql", "Microsoft.Data.SqlClient", KnownProviders.SqlServer, "Server=sqlserver", [], []);
        Run(
            () => _window.OpenConnection(sqlServer),
            () => Press(Key.N.WithCtrl),
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl));

        ConnectionTab sqlConnection = _window.Workspace.ConnectionTabs.Single(connection => connection.Spec.Name == "sql");
        ConnectionTab postgresConnection = _window.Workspace.ConnectionTabs.Single(connection => connection.Spec.Name == "alpha");
        Assert.Equal(2, sqlConnection.QueryTabs.Count);
        Assert.Equal(2, postgresConnection.QueryTabs.Count);
        foreach (QueryTab query in sqlConnection.QueryTabs)
        {
            Assert.Same(SqlHighlighting.For(KnownProviders.SqlServer), _window.EditorFor(query)!.HighlightingDefinition);
        }

        foreach (QueryTab query in postgresConnection.QueryTabs)
        {
            Assert.Same(SqlHighlighting.For(KnownProviders.PostgreSql), _window.EditorFor(query)!.HighlightingDefinition);
        }
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(10, 4)]
    [InlineData(21, 8)]
    [InlineData(-1, 0)]
    public void The_editor_gets_40_percent_of_the_rows_and_at_least_three(int area, int editor)
    {
        Assert.Equal(editor, MainWindow.EditorRows(area));
    }

    [Fact]
    public void Ctrl_N_adds_a_query_after_the_selected_one_selects_it_and_focuses_its_editor()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl));

        Assert.Equal(["Query 1", "Query 2"], Titles());
        Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title);
        Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus);
        Assert.Equal(" alpha ▾ ┃ Query 1 │ Query 2 │", screens[^1].Text(0));
    }

    [Fact]
    public void Esc_in_the_editor_and_in_the_results_is_taken_and_does_not_quit()
    {
        bool editorTaken = false;
        bool resultsTaken = false;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => editorTaken = _app.Keyboard.RaiseKeyDownEvent(Key.Esc),
            () => Press(Key.Tab),
            () => resultsTaken = _app.Keyboard.RaiseKeyDownEvent(Key.Esc),
            () => Assert.False(_window.StopRequested));

        Assert.True(editorTaken);
        Assert.True(resultsTaken);
        Assert.False(_window.QuitRequested);
    }

    [Fact]
    public void Ctrl_F4_closes_an_empty_query_without_asking_and_selects_the_one_to_its_right()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.PageUp.WithCtrl),
            () =>
            {
                using var watch = new DialogWatch(_app, "Close query", "Close");
                Press(Key.F4.WithCtrl);
                Assert.False(watch.Opened);
            });

        // Query 2 closed: the tab to its right, Query 3, is selected.
        Assert.Equal(["Query 1", "Query 3"], Titles());
        Assert.Equal("Query 3", _window.Workspace.SelectedQueryTab!.Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_a_modified_query_asks_with_its_title_and_Cancel_keeps_it(bool middleClick)
    {
        string? message = null;
        string? defaultButton = null;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "select 1",
            () =>
            {
                using var watch = new DialogWatch(_app, "Close query", "Cancel");
                if (middleClick) MiddleClickTab("Query 1");
                else Press(Key.F4.WithCtrl);
                watch.Finish();
                message = watch.Message;
                defaultButton = watch.DefaultButton;
            });

        Assert.Contains("\"Query 1\" has changes that are not saved", message, StringComparison.Ordinal);
        Assert.Equal("Close", defaultButton);
        Assert.Equal(["Query 1"], Titles());
        Assert.Equal("select 1", _window.Workspace.SelectedQueryTab!.Text);
    }

    [Fact]
    public void Ctrl_F4_on_a_modified_query_closes_it_when_Close_is_chosen()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "select 1",
            () =>
            {
                using var watch = new DialogWatch(_app, "Close query", "Close");
                Press(Key.F4.WithCtrl);
                watch.Finish();
            });

        Assert.Empty(_window.Workspace.SelectedConnectionTab!.QueryTabs);
    }

    [Fact]
    public void Ctrl_Shift_F4_closes_a_connection_with_no_modified_query_without_asking()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () =>
            {
                using var watch = new DialogWatch(_app, "Close connection", "Close");
                Press(Key.F4.WithCtrl.WithShift);
                Assert.False(watch.Opened);
            });

        Assert.Equal(["alpha"], _window.Workspace.ConnectionTabs.Select(tab => tab.Title));
    }

    [Fact]
    public void Ctrl_Shift_F4_with_modified_queries_names_how_many_and_Cancel_keeps_the_connection()
    {
        string? message = null;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedConnectionTab!.QueryTabs[0])!.Text = "a",
            () => _window.EditorFor(_window.Workspace.SelectedConnectionTab!.QueryTabs[1])!.Text = "b",
            () =>
            {
                using var watch = new DialogWatch(_app, "Close connection", "Cancel");
                Press(Key.F4.WithCtrl.WithShift);
                watch.Finish();
                message = watch.Message;
            });

        Assert.Contains("alpha has 2 query tabs with changes that are not saved", message, StringComparison.Ordinal);
        Assert.Single(_window.Workspace.ConnectionTabs);
    }

    [Fact]
    public void Ctrl_Shift_F4_with_one_modified_query_says_query_tab_in_the_singular_and_Close_closes_the_connection()
    {
        string? message = null;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "a",
            () =>
            {
                using var watch = new DialogWatch(_app, "Close connection", "Close");
                Press(Key.F4.WithCtrl.WithShift);
                watch.Finish();
                message = watch.Message;
            });

        Assert.Contains("alpha has 1 query tab with changes", message, StringComparison.Ordinal);
        Assert.Empty(_window.Workspace.ConnectionTabs);
    }

    [Fact]
    public void Ctrl_PageDown_and_Ctrl_PageUp_move_between_query_tabs_and_wrap()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.PageDown.WithCtrl),
            () => Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab!.Title),
            () => Press(Key.PageUp.WithCtrl),
            () => Assert.Equal("Query 3", _window.Workspace.SelectedQueryTab!.Title));

        Assert.Equal(" alpha ▾ ┃ Query 1 │ Query 2 │ Query 3 │", screens[^1].Text(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Page_shortcuts_move_between_connections_and_wrap(bool ctrlShift)
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus),
            () => Press(ctrlShift ? Key.PageDown.WithCtrl.WithShift : Key.PageDown.WithAlt),
            () => Assert.Equal("alpha", _window.Workspace.SelectedConnectionTab!.Title),
            () => Press(ctrlShift ? Key.PageUp.WithCtrl.WithShift : Key.PageUp.WithAlt),
            () => Assert.Equal("beta", _window.Workspace.SelectedConnectionTab!.Title));
    }

    [Fact]
    public void The_tab_chords_move_between_query_tabs_and_connections_in_the_form_the_terminal_sends()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => Press(new Key('[').WithCtrl.WithShift),
            () => Assert.Equal("alpha", _window.Workspace.SelectedConnectionTab!.Title),
            () => Press(Kitty("\u001b[93;6u")),
            () => Assert.Equal("beta", _window.Workspace.SelectedConnectionTab!.Title),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => Press(new Key('[').WithCtrl),
            () => Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title),
            () => Press(Kitty("\u001b[93;5u")),
            () => Assert.Equal("Query 3", _window.Workspace.SelectedQueryTab!.Title),
            () => Press(Kitty("\u001b[91;5u")),
            () => Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title),
            () => Press(new Key(']').WithCtrl),
            () => Assert.Equal("Query 3", _window.Workspace.SelectedQueryTab!.Title));
    }

    [Fact]
    public void The_legacy_byte_of_Ctrl_right_bracket_moves_to_the_next_query_tab_and_Escape_never_switches()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.Esc),
            () => Assert.True(_window.Workspace.SelectedQueryTab!.Title == "Query 3", "Escape does not switch tabs"),
            () => Press(Key.D5.WithCtrl),
            () => Assert.True(_window.Workspace.SelectedQueryTab!.Title == "Query 1", "the legacy byte 0x1D wraps to Query 1"),
            () => Press(Key.PageUp.WithCtrl),
            () => Assert.True(_window.Workspace.SelectedQueryTab!.Title == "Query 3", "the paging key still works as an alternate"));
    }

    [Fact]
    public void Choosing_Previous_query_and_Next_connection_in_the_palette_runs_their_canonical_keys()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => ChooseInPalette("previous tab"),
            () => Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => ChooseInPalette("next connection"),
            () => Assert.Equal("alpha", _window.Workspace.SelectedConnectionTab!.Title));
    }

    // The key a terminal sends for a kitty keyboard protocol sequence, as the fork's parser reads it.
    private static Key Kitty(string sequence) => new AnsiKeyboardParser().IsKeyboard(sequence)!.GetKey(sequence)!;

    [Fact]
    public void F6_moves_the_focus_between_the_editor_and_the_results_pane()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () =>
            {
                Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus);
                Press(Key.F6);
            },
            () =>
            {
                Assert.True(_window.ResultsView.HasFocus);
                Assert.False(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus);
                Press(Key.F6);
            },
            () => Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus));
    }

    [Fact]
    public void Ctrl_O_shows_the_connections_dialog_and_Esc_returns_to_the_window_with_no_connection_open()
    {
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionsDialog>(dialog =>
                {
                    Assert.Equal("Connections", dialog.Title);
                    Press(Key.Esc);
                }),
            ]);
        player.Start();

        List<TerminalScreen> screens = Run(() => Press(Key.O.WithCtrl));

        player.Finish();
        _ = screens[^1].RowOf("No connection open. Ctrl+O opens one.");
        Assert.Equal(0, _tester.Started);
    }

    [Fact]
    public void A_connection_chosen_in_the_connections_dialog_is_opened_as_a_tab()
    {
        // The connection gives a password placeholder: a PostgreSQL login with no password would ask for one, which depends on the machine's pgpass file.
        File.WriteAllText(_path, "{ \"secrets\": { \"aws\": { \"region\": \"ap-south-1\" } }, \"connections\": { \"alpha\": { \"provider\": \"Npgsql\", \"connectionString\": \"Host=postgres;Database=alpha;Password=${aws-secret:dev/db}\" } } }");
        var window = new MainWindow(_app, DbxConfigFile.Load(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
                PlayerStep.On<ConnectingDialog>(_ => _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "sk", TimeSpan.FromMilliseconds(5))), () => _tester.Started > 0),
            ]);
        player.Start();

        TerminalHarness.RunWindow(_app, window, Width, Height, () => Press(Key.O.WithCtrl));

        player.Finish();
        Assert.Equal("alpha", window.Workspace.SelectedConnectionTab?.Spec.Name);
    }

    [Fact]
    public void At_startup_with_no_connection_open_the_connections_dialog_is_shown_once()
    {
        using var player = new DialogPlayer(_app, null, [PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Esc))]);
        player.Start();

        Run(() => _window.OpenConnectionsAtStartup());

        // The second call does nothing: a dialog here would be an unexpected one, and the player fails the test.
        Run(() => _window.OpenConnectionsAtStartup());
        player.Finish();
    }

    [Fact]
    public void At_startup_with_a_connection_open_the_connections_dialog_is_not_shown()
    {
        Run(() =>
        {
            _window.OpenConnection(WorkspaceTests.Spec("alpha"));
            _window.OpenConnectionsAtStartup();
            Assert.Same(_window, _app.TopRunnableView);
        });
    }

    [Fact]
    public void At_startup_with_no_connection_in_the_config_the_add_dialog_opens_and_a_saved_connection_that_connects_is_opened()
    {
        File.WriteAllText(_path, "{ \"connections\": {} }");
        var window = new MainWindow(_app, ConfigFixtures.At(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionEditDialog>(edit =>
                {
                    Assert.Equal("Add connection", edit.Title);
                    edit.NameField.Text = "gamma";
                    edit.ConnectionField.Text = "Host=gamma;Database=g";
                    Choose(edit, "OK");
                }),
                PlayerStep.On<ConnectingDialog>(
                    _ => _tester.Succeed(new ConnectionTestResult("16.2", "postgres", "g", TimeSpan.FromMilliseconds(250))),
                    () => _tester.Started > 0),
            ]);
        player.Start();

        TerminalHarness.RunWindow(_app, window, Width, Height, () => window.OpenConnectionsAtStartup());
        player.Finish();

        Assert.Equal("gamma", window.Config.Connections.Single().Name);
        Assert.Equal("gamma", Assert.Single(window.Workspace.ConnectionTabs).Title);
    }

    [Fact]
    public void At_startup_a_saved_connection_whose_attempt_fails_shows_the_connections_dialog_with_it_selected_and_the_outcome()
    {
        File.WriteAllText(_path, "{ \"connections\": {} }");
        var window = new MainWindow(_app, ConfigFixtures.At(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        const string error = "connection 'gamma': login failed for user 'dev'";
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionEditDialog>(edit =>
                {
                    edit.NameField.Text = "gamma";
                    edit.ConnectionField.Text = "Host=gamma;Database=g";
                    Choose(edit, "OK");
                }),
                PlayerStep.On<ConnectingDialog>(_ => _tester.Fail(error), () => _tester.Started > 0),
                PlayerStep.On<ConnectionsDialog>(dialog =>
                {
                    Assert.Equal(0, dialog.Selection);
                    Assert.Equal(error, dialog.Status);
                    Assert.Equal("gamma", dialog.Config.Connections.Single().Name);
                    Press(Key.Esc);
                }),
            ]);
        player.Start();

        TerminalHarness.RunWindow(_app, window, Width, Height, () => window.OpenConnectionsAtStartup());
        player.Finish();

        Assert.Empty(window.Workspace.ConnectionTabs);
    }

    [Fact]
    public void At_startup_a_cancelled_add_opens_nothing_and_leaves_the_file_unchanged()
    {
        const string text = "{ \"connections\": {} }";
        File.WriteAllText(_path, text);
        var window = new MainWindow(_app, ConfigFixtures.At(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        using var player = new DialogPlayer(_app, null, [PlayerStep.On<ConnectionEditDialog>(_ => Press(Key.Esc))]);
        player.Start();

        // No connections dialog follows: the player fails the test when a dialog is open after its steps.
        TerminalHarness.RunWindow(_app, window, Width, Height, () => window.OpenConnectionsAtStartup());
        player.Finish();

        Assert.Empty(window.Config.Connections);
        Assert.Empty(window.Workspace.ConnectionTabs);
        Assert.Equal(text, File.ReadAllText(_path));
    }

    [Fact]
    public void At_startup_a_first_connection_saved_without_its_password_opens_with_the_typed_one_and_asks_nothing()
    {
        File.WriteAllText(_path, "{ \"connections\": {} }");
        var window = new MainWindow(_app, ConfigFixtures.At(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionEditDialog>(edit =>
                {
                    edit.NameField.Text = "gamma";
                    edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                    edit.PasswordField.Text = "Typed-7";
                    Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                    Choose(edit, "OK");
                }),

                // The next dialog is the connecting window: a password prompt here would fail the step.
                PlayerStep.On<ConnectingDialog>(
                    _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                    () => _tester.Started > 0),
            ]);
        player.Start();

        TerminalHarness.RunWindow(_app, window, Width, Height, () => window.OpenConnectionsAtStartup());
        player.Finish();

        ConnectionTab tab = Assert.Single(window.Workspace.ConnectionTabs);
        Assert.Equal("Typed-7", tab.Spec.Password?.Value);
        Assert.Equal("Typed-7", _tester.LastSpec.Password?.Value);
        Assert.Equal("Server=sql;Database=g;User ID=sa", tab.Spec.ConnectionString);
        Assert.DoesNotContain("Typed-7", File.ReadAllText(_path), StringComparison.Ordinal);
    }

    [Fact]
    public void At_startup_a_first_connection_saved_without_its_password_and_cancelled_is_not_asked_for_again_by_Enter_in_the_connections_dialog()
    {
        const string typed = "Typed-8";
        File.WriteAllText(_path, "{ \"connections\": {} }");
        var window = new MainWindow(_app, ConfigFixtures.At(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        string? status = null;
        int? selection = null;
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionEditDialog>(edit =>
                {
                    edit.NameField.Text = "gamma";
                    edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                    edit.PasswordField.Text = typed;
                    Assert.Equal(CheckState.UnChecked, edit.SavePasswordBox.Value);
                    Choose(edit, "OK");
                }),

                // The attempt is cancelled in the connecting window: the connections dialog opens with the password kept for its connection.
                PlayerStep.On<ConnectingDialog>(_ => Press(Key.Esc), () => _tester.Started == 1),
                PlayerStep.On<ConnectionsDialog>(dialog =>
                {
                    status = dialog.Status;
                    selection = dialog.Selection;
                    Press(Key.Enter);
                }),

                // No prompt: the next dialog is the connecting window of the second attempt.
                PlayerStep.On<ConnectingDialog>(
                    _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                    () => _tester.Started == 2),
            ]);
        player.Start();

        TerminalHarness.RunWindow(_app, window, Width, Height, () => window.OpenConnectionsAtStartup());
        player.Finish();

        Assert.Equal("Cancelled.", status);
        Assert.Equal(0, selection);
        Assert.Equal(2, _tester.Started);
        Assert.Equal(typed, _tester.LastSpec.Password?.Value);
        ConnectionTab tab = Assert.Single(window.Workspace.ConnectionTabs);
        Assert.Equal(typed, tab.Spec.Password?.Value);
        Assert.DoesNotContain(typed, File.ReadAllText(_path), StringComparison.Ordinal);
    }

    [Fact]
    public void At_startup_a_first_connection_saved_without_its_password_whose_test_fails_is_asked_for_by_Enter_in_the_connections_dialog()
    {
        const string typed = "Typed-9";
        const string retyped = "Retyped-9";
        File.WriteAllText(_path, "{ \"connections\": {} }");
        var window = new MainWindow(_app, ConfigFixtures.At(_path), EditFile, Reload, _ => _tester, schemas: _ => new FakeSchemaLoader());
        bool prompted = false;
        using var player = new DialogPlayer(
            _app,
            null,
            [
                PlayerStep.On<ConnectionEditDialog>(edit =>
                {
                    edit.NameField.Text = "gamma";
                    edit.ConnectionField.Text = "Server=sql;Database=g;User ID=sa";
                    edit.PasswordField.Text = typed;
                    Choose(edit, "OK");
                }),

                // The attempt fails, maybe because of the password: the connections dialog does not keep it.
                PlayerStep.On<ConnectingDialog>(_ => _tester.Fail("Login failed for user 'sa'."), () => _tester.Started == 1),
                PlayerStep.On<ConnectionsDialog>(_ => Press(Key.Enter)),
                PlayerStep.On<PasswordPromptDialog>(prompt =>
                {
                    prompted = true;
                    prompt.PasswordField.Text = retyped;
                    Choose(prompt, "OK");
                }),
                PlayerStep.On<ConnectingDialog>(
                    _ => _tester.Succeed(new ConnectionTestResult("16.2", "sqlserver", "g", TimeSpan.FromMilliseconds(250))),
                    () => _tester.Started == 2),
            ]);
        player.Start();

        TerminalHarness.RunWindow(_app, window, Width, Height, () => window.OpenConnectionsAtStartup());
        player.Finish();

        Assert.True(prompted);
        Assert.Equal(2, _tester.Started);
        Assert.Equal(retyped, _tester.LastSpec.Password?.Value);
        ConnectionTab tab = Assert.Single(window.Workspace.ConnectionTabs);
        Assert.Equal(retyped, tab.Spec.Password?.Value);
    }

    [Fact]
    public void Ctrl_Q_quits_when_no_query_is_modified()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () =>
            {
                using var watch = new DialogWatch(_app, "Quit", "Cancel");
                Press(Key.Q.WithCtrl);
                Assert.False(watch.Opened);
            });

        Assert.True(_window.QuitRequested);
    }

    [Fact]
    public void Ctrl_Q_with_a_modified_query_asks_with_Quit_as_the_default_and_Cancel_keeps_running()
    {
        string? defaultButton = null;
        string? message = null;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "select 1",
            () =>
            {
                using var watch = new DialogWatch(_app, "Quit", "Cancel");
                Press(Key.Q.WithCtrl);
                watch.Finish();
                defaultButton = watch.DefaultButton;
                message = watch.Message;
            });

        Assert.False(_window.QuitRequested);
        Assert.Equal("Quit", defaultButton);
        Assert.Contains("1 query tab has changes that are not saved", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_Q_with_a_modified_query_quits_when_Quit_is_chosen()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "select 1",
            () =>
            {
                using var watch = new DialogWatch(_app, "Quit", "Quit");
                Press(Key.Q.WithCtrl);
                watch.Finish();
            });

        Assert.True(_window.QuitRequested);
    }

    [Fact]
    public void Ctrl_P_opens_the_palette_with_the_commands_of_the_state_and_no_others()
    {
        string drawn = string.Empty;
        Run(() =>
        {
            using var watch = new PaletteWatch(_app, (_, text) => drawn = text());
            Press(CommandPalette.OpenKey);
            watch.Finish();
        });

        Assert.Contains("Connections", drawn, StringComparison.Ordinal);
        Assert.Contains("Edit config", drawn, StringComparison.Ordinal);
        Assert.Contains("Quit", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("New query", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Switch pane", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void The_palette_with_a_connection_and_two_queries_lists_exactly_the_available_commands()
    {
        string drawn = string.Empty;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () =>
            {
                using var watch = new PaletteWatch(_app, (_, text) => drawn = text());
                Press(CommandPalette.OpenKey);
                watch.Finish();
            });

        // Beta is selected, with one query tab: its Tab 1 is listed, and no other numbered tab.
        IReadOnlyList<string> expected = DbxHints.PaletteCommands(new CommandState(true, true, true, false, true, false, TabCount: 1)).Select(command => command.Name).ToList();
        Assert.Equal(["Connection menu", "Connections", "New query", "Close tab", "Close connection", "Open…", "Previous connection", "Next connection", "Tab 1", "Switch pane", "Edit config", "Run", "Find", "Find next", "Find previous", "Complete", "Show definition", "Toggle comment", "Refresh schema", "Quit"], expected);
        foreach (string name in expected)
        {
            Assert.Contains(name, drawn, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Previous query", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Next query", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Alt_digits_select_the_tab_of_that_number_from_the_editor_and_the_results_pane_and_are_not_typed_into_the_editor()
    {
        Run(
            () => _offersTestTab = true,
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.N.WithCtrl),
            () => Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus),
            () => Press(Key.D1.WithAlt),
            () => Assert.Equal("Tables and views", _window.Workspace.SelectedBuiltInTab?.Kind.Name),
            () => Press(Key.D4.WithAlt),
            () => Assert.Equal("Tables and views", _window.Workspace.SelectedBuiltInTab?.Kind.Name),
            () => Press(Key.D3.WithAlt),
            () => Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title),
            () => Press(Key.D2.WithAlt),
            () => Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab!.Title),
            () => Press(Key.F6),
            () => Assert.True(_window.ResultsView.HasFocus),
            () => Press(Key.D3.WithAlt),
            () => Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title));

        Assert.All(_window.Workspace.SelectedConnectionTab!.QueryTabs, query => Assert.Equal(string.Empty, query.Text));
    }

    [Fact]
    public void The_palette_lists_Tab_N_only_for_the_tabs_the_connection_has_and_choosing_one_selects_it()
    {
        static List<string> NumberedTabs(MainWindow window) => DbxHints.PaletteCommands(CommandState.Of(window.Workspace))
            .Select(command => command.Name)
            .Where(name => name.StartsWith("Tab ", StringComparison.Ordinal))
            .ToList();

        Run(
            () => _offersTestTab = true,
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Assert.Equal(["Tab 1"], NumberedTabs(_window)),
            () => Press(Key.N.WithCtrl),
            () => Assert.Equal(["Tab 1", "Tab 2"], NumberedTabs(_window)),
            () => Press(Key.N.WithCtrl),
            () => Assert.Equal(["Tab 1", "Tab 2", "Tab 3"], NumberedTabs(_window)),
            () => ChooseInPalette("tab 1"),
            () => Assert.Equal("Tables and views", _window.Workspace.SelectedBuiltInTab?.Kind.Name));
    }

    [Fact]
    public void Choosing_New_query_in_the_palette_runs_its_key()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => ChooseInPalette("new query"));

        Assert.Equal(["Query 1", "Query 2"], Titles());
    }

    [Fact]
    public void The_palette_Complete_opens_the_completion_in_committing_mode_in_the_shown_editor()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                Press(new Key('s'));
                Press(new Key('e'));
            },
            () => ChooseInPalette("complete"),
            () =>
            {
                QueryEditor editor = _window.EditorFor(_window.Workspace.SelectedQueryTab!)!;
                Assert.True(editor.Completion.IsOpen);
                Assert.Equal(CompletionMode.Committing, editor.Completion.Mode);
                Assert.True(editor.HasFocus);
            });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clicking_selector_or_Alt_D_opens_the_connections_menu_and_a_choice_selects_that_connection(bool keyboard)
    {
        using var player = new DialogPlayer(_app, null,
        [
            PlayerStep.Palette(_ =>
            {
                _app.LayoutAndDraw();
                int row = FindDrawnRow("alpha_one");
                Assert.True(row > 0);
                Assert.Contains("● beta", DrawnRowText(row + 1), StringComparison.Ordinal);
                Assert.Contains("Open connection…", DrawnRowText(row + 2), StringComparison.Ordinal);
                Assert.Contains("^O", DrawnRowText(row + 2), StringComparison.Ordinal);
                Click(DrawnRowText(row).IndexOf("alpha_one", StringComparison.Ordinal), row);
            }),
        ]);
        player.Start();
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha_one")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => { if (keyboard) Press(Key.D.WithAlt); else Click(1, 0); });
        player.Finish();
        Assert.Equal("alpha_one", _window.Workspace.SelectedConnectionTab!.Title);
        Assert.Equal(" alpha_one ▾ ┃ Query 1 │", screens[^1].Text(0));
    }

    [Fact]
    public void The_menu_entry_Open_connection_shows_the_connections_dialog_and_Esc_returns_to_the_window()
    {
        using var player = new DialogPlayer(_app, null,
        [
            PlayerStep.Palette(_ =>
            {
                _app.LayoutAndDraw();
                int row = FindDrawnRow("Open connection…");
                Click(DrawnRowText(row).IndexOf("Open", StringComparison.Ordinal), row);
            }),
            PlayerStep.On<ConnectionsDialog>(dialog =>
            {
                Assert.Equal("Connections", dialog.Title);
                Press(Key.Esc);
            }),
        ]);
        player.Start();
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Click(1, 0));
        player.Finish();
        Assert.Equal(0, _tester.Started);
        Assert.Equal("alpha", _window.Workspace.SelectedConnectionTab!.Title);
    }

    [Fact]
    public void A_release_alone_does_not_open_the_connections_menu()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () =>
            {
                InputInjectionEvent release = new MouseInjectionEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = new(1, 0) });
                _app.InjectSequence([release]);
            },
            () => Assert.Same(_window, _app.TopRunnableView));
    }

    [Fact]
    public void A_click_on_the_selector_separator_does_nothing()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Click(" alpha ▾ ┃".IndexOf('┃'), 0),
            () => Assert.Same(_window, _app.TopRunnableView));
    }

    [Fact]
    public void A_click_on_a_query_tab_to_the_right_of_the_selector_selects_it_and_focuses_its_editor()
    {
        int column = -1;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => column = DrawnRowText(0).IndexOf("Query 1", StringComparison.Ordinal) + 1,
            () => Click(column, 0),
            () =>
            {
                Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab!.Title);
                Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus);
            });
    }

    [Fact]
    public void Middle_click_on_background_query_closes_it_without_selecting_it()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => MiddleClickTab("Query 1"),
            () =>
            {
                Assert.Equal(["Query 2"], Titles());
                Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title);
            });
    }

    [Fact]
    public void Right_click_on_background_tab_closes_it_without_selecting_it()
    {
        using var player = new DialogPlayer(_app, null,
        [
            PlayerStep.Palette(_ =>
            {
                Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title);
                _app.LayoutAndDraw();
                int row = FindDrawnRow("Close others");
                Click(DrawnRowText(row - 1).IndexOf("Close", StringComparison.Ordinal), row - 1);
            }),
        ]);
        player.Start();
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => RightClick(DrawnRowText(0).IndexOf("Query 1", StringComparison.Ordinal) + 1, 0));
        player.Finish();
        Assert.Equal(["Query 2"], Titles());
        Assert.Equal("Query 2", _window.Workspace.SelectedQueryTab!.Title);
    }

    [Fact]
    public void Right_click_on_builtin_close_others_keeps_it_and_confirms_modified_queries()
    {
        _offersTestTab = true;
        string? message = null;
        using var player = new DialogPlayer(_app, null,
        [
            PlayerStep.Palette(_ =>
            {
                Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab!.Title);
                _app.LayoutAndDraw();
                int row = FindDrawnRow("Close others");
                Click(DrawnRowText(row).IndexOf("Close others", StringComparison.Ordinal), row);
            }),
            PlayerStep.Titled("Close tabs", dialog =>
            {
                message = dialog.Text;
                dialog.Buttons.Single(button => button.Text.TrimStart('_') == "Cancel").InvokeCommand(Command.Accept);
            }),
        ]);
        player.Start();
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "select 1",
            () => RightClick(DrawnRowText(0).IndexOf("Tables and views", StringComparison.Ordinal) + 1, 0));
        player.Finish();
        Assert.Contains("1 query tab has changes that are not saved", message, StringComparison.Ordinal);
        Assert.Equal(2, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
        Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab!.Title);
    }

    [Theory]
    [InlineData("Close others", 1, "Tables and views")]
    [InlineData("Close all", 0, null)]
    public void Tab_menu_batch_close_keeps_clicked_builtin_or_leaves_connection_open(string choice, int count, string? selected)
    {
        _offersTestTab = true;
        using var player = new DialogPlayer(_app, null,
        [
            PlayerStep.Palette(_ =>
            {
                _app.LayoutAndDraw();
                int row = FindDrawnRow(choice);
                Click(DrawnRowText(row).IndexOf(choice, StringComparison.Ordinal), row);
            }),
        ]);
        player.Start();
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => RightClick(DrawnRowText(0).IndexOf("Tables and views", StringComparison.Ordinal) + 1, 0));
        player.Finish();
        Assert.Equal(count, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
        Assert.Equal(selected, _window.Workspace.SelectedTab?.Title);
        Assert.Single(_window.Workspace.ConnectionTabs);
    }

    [Fact]
    public void Clicking_past_the_query_tabs_does_nothing()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => Click(40, 0),
            () => Assert.Equal("beta", _window.Workspace.SelectedConnectionTab!.Title));
    }

    [Fact]
    public void Ctrl_Shift_brackets_switch_connections_and_the_top_row_follows()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => Press(new Key('[').WithCtrl.WithShift),
            () => Assert.Equal("alpha", _window.Workspace.SelectedConnectionTab!.Title),
            () => Press(new Key(']').WithCtrl.WithShift),
            () => Assert.Equal("beta", _window.Workspace.SelectedConnectionTab!.Title));

        Assert.Equal(" beta ▾ ┃ Query 1 │", screens[^1].Text(0));
    }

    [Fact]
    public void With_no_connection_the_second_row_is_a_rule_across_the_window()
    {
        TerminalScreen screen = Run()[0];

        Assert.Equal(new string('─', Width), screen.Text(1));
    }

    [Fact]
    public void With_a_connection_the_second_row_is_a_rule_and_the_editor_starts_on_the_row_below_it()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl));

        TerminalScreen screen = screens[^1];
        Assert.Equal(new string('─', Width), screen.Text(1));
        Assert.Equal(string.Empty, screen.Text(2));
        Assert.Equal(" alpha ▾ ┃ Query 1 │ Query 2 │", screen.Text(0));
        Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus);
    }

    [Fact]
    public void The_rule_is_drawn_in_the_target_colour_on_the_window_background_and_not_on_the_bar_background()
    {
        TerminalScreen screen = Run()[0];

        var rule = screen.Cells[1][0].Attribute;
        Assert.Equal(BarColors.TargetBackground, rule.Foreground);
        Assert.NotEqual(BarColors.Background, rule.Background);
        Assert.Equal(rule.Background, screen.Cells[2][0].Attribute.Background);
    }

    [Fact]
    public void The_selected_tab_is_drawn_bold_dark_text_on_yellow_and_the_others_in_the_muted_text_on_the_bar()
    {
        TerminalScreen screen = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl))[^1];

        // Query 1 is not selected here: Query 2 was the last one made. Query 1 and the separator are the unselected cells.
        Assert.Equal(" alpha ▾ ┃ Query 1 │ Query 2 │", screen.Text(0));
        Assert.Equal(TabBar.MutedText, screen.At("Query 1").Foreground);
        Assert.Equal(BarColors.Background, screen.At("Query 1").Background);
        Assert.Equal(TabBar.MutedText, screen.At("│").Foreground);
        Assert.Equal(BarColors.Background, screen.At("│").Background);
    }

    [Fact]
    public void A_selected_query_tab_is_drawn_on_the_yellow_background_in_bold_dark_text()
    {
        TerminalScreen screen = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl))[^1];

        var selected = screen.At("Query 2");
        Assert.Equal(TabBar.SelectedText, selected.Foreground);
        Assert.Equal(TabBar.SelectedBackground, selected.Background);
        Assert.True(selected.Style.HasFlag(Terminal.Gui.Drawing.TextStyle.Bold));
        Assert.Equal(new Terminal.Gui.Drawing.Color(0xEB, 0xCB, 0x8B), TabBar.SelectedBackground);
    }

    [Fact]
    public void Clicking_the_New_hint_runs_the_new_query_command_as_the_key_does()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => ClickHint("^N New"));

        Assert.Equal(["Query 1", "Query 2"], Titles());
    }

    [Fact]
    public void Ctrl_Shift_F4_closes_the_selected_connection_and_keeps_the_others()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _window.OpenConnection(WorkspaceTests.Spec("beta")),
            () => Press(Key.F4.WithCtrl.WithShift));

        Assert.Equal(["alpha"], _window.Workspace.ConnectionTabs.Select(tab => tab.Title));
    }

    [Fact]
    public void F4_without_a_save_does_not_reload_and_edits_the_config_with_the_dbx_schema_and_check()
    {
        string? name = null;
        Uri? schema = null;
        int checks = 0;
        var window = new MainWindow(
            _app,
            ConfigFixtures.At(_path, "alpha"),
            (_, path, options) =>
            {
                name = options.HostName;
                schema = options.Schema;
                checks = options.Checks.Count;
                _edited.Add(path);
                return new HostedEditResult(false);
            },
            Reload);

        TerminalHarness.RunWindow(_app, window, Width, Height, () => Press(Key.F4));

        Assert.Equal([_path], _edited);
        Assert.Empty(_reloaded);
        Assert.Equal("dbx", name);
        Assert.Equal(new Uri(DbxConfig.SchemaUri), schema);
        Assert.Equal(1, checks);
    }

    [Fact]
    public void F4_after_a_save_loads_the_config_again_and_keeps_the_open_tabs()
    {
        DbxConfig reloaded = ConfigFixtures.At(_path, "alpha", "gamma");
        _editResult = new HostedEditResult(true);
        _reloadResult = (reloaded, null);

        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => Press(Key.F4));

        Assert.Equal([_path], _reloaded);
        Assert.Same(reloaded, _window.Config);
        Assert.Equal(["Query 1", "Query 2"], Titles());
    }

    [Fact]
    public void F4_after_a_save_that_does_not_load_shows_its_message_in_the_hints_until_the_next_key()
    {
        _editResult = new HostedEditResult(true);
        DbxConfig original = _window.Config;
        _reloadResult = (null, "Configuration file 'dbx.json': broken (and 10 more problems)");

        List<TerminalScreen> screens = Run(
            () => Press(Key.F4),
            () => Press(Key.F6));

        // The message is 60 columns, and the left text has 58 beside the right part and its gap, so the message is cut at its last word.
        Assert.StartsWith("Configuration file 'dbx.json': broken (and 10 more proble…", screens[1].Text(HintsRow), StringComparison.Ordinal);
        Assert.EndsWith("^P Commands  ^Q Quit", screens[1].Text(HintsRow), StringComparison.Ordinal);
        Assert.Same(original, _window.Config);
        Assert.StartsWith("^O Connect", screens[2].Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void F4_on_a_config_file_that_does_not_exist_creates_it_and_opens_it_in_cfgedit()
    {
        File.Delete(_path);

        Run(() => Press(Key.F4));

        Assert.Equal([_path], _edited);
        Assert.Equal(
            "{\n  \"$schema\": \"" + DbxConfig.SchemaUri + "\",\n  \"connections\": {}\n}\n",
            File.ReadAllText(_path));
    }

    [Fact]
    public void F4_on_a_config_file_that_cannot_be_created_shows_the_message_and_opens_nothing()
    {
        // The path is a folder: the file cannot be created at it.
        File.Delete(_path);
        Directory.CreateDirectory(_path);
        try
        {
            List<TerminalScreen> screens = Run(() => Press(Key.F4));

            Assert.Empty(_edited);
            Assert.StartsWith("Configuration file", screens[1].Text(HintsRow), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(_path);
            File.WriteAllText(_path, "{}");
        }
    }

    [Fact]
    public void Quitting_with_the_editor_focused_is_still_handled_by_the_window()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus),
            () => Press(Key.Q.WithCtrl));

        Assert.True(_window.QuitRequested);
    }

    [Fact]
    public void A_connection_whose_provider_offers_the_tables_and_views_tab_opens_on_only_that_tab_and_shows_its_view()
    {
        List<TerminalScreen> screens = Run(
            () => _offersTestTab = true,
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")));

        ConnectionTab connection = _window.Workspace.SelectedConnectionTab!;
        BuiltInTab tab = Assert.IsType<BuiltInTab>(Assert.Single(connection.Tabs));
        Assert.Equal(BuiltInTabs.TablesAndViews, tab.Kind);
        Assert.Same(tab, _window.Workspace.SelectedBuiltInTab);
        Assert.Empty(connection.QueryTabs);
        Assert.Equal(" alpha ▾ ┃ Tables and views │", screens[^1].Text(0));
        Assert.Single(_views);
        Assert.True(_views[0].Visible);
        Assert.True(_views[0].HasFocus);
    }

    [Fact]
    public void A_connection_whose_provider_offers_no_built_in_tab_opens_on_query_1()
    {
        List<TerminalScreen> screens = Run(() => _window.OpenConnection(WorkspaceTests.Spec("alpha")));

        Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab!.Title);
        Assert.Null(_window.Workspace.SelectedBuiltInTab);
        Assert.Empty(_views);
        Assert.Equal(" alpha ▾ ┃ Query 1 │", screens[^1].Text(0));
    }

    [Fact]
    public void Ctrl_N_after_opening_on_the_tables_and_views_tab_adds_Query_1_after_it()
    {
        Run(
            () => _offersTestTab = true,
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl));

        ConnectionTab connection = _window.Workspace.SelectedConnectionTab!;
        Assert.IsType<BuiltInTab>(connection.Tabs[0]);
        Assert.Equal(["Query 1"], Titles());
        Assert.Same(connection.QueryTabs[0], _window.Workspace.SelectedQueryTab);
        Assert.Equal(1, connection.SelectedIndex);
    }

    [Fact]
    public void Opening_the_built_in_tab_from_the_open_list_shows_its_view_and_hides_the_editor_and_the_results()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))));

        TerminalScreen screen = screens[^1];
        Assert.Single(_views);
        Assert.True(_views[0].Visible);
        Assert.True(_views[0].HasFocus);
        Assert.False(_window.EditorFor(_window.Workspace.ConnectionTabs[0].QueryTabs[0])!.Visible);
        Assert.Null(_window.Workspace.SelectedQueryTab);
        Assert.DoesNotContain("Results", string.Concat(Enumerable.Range(0, Height).Select(screen.Text)), StringComparison.Ordinal);
        Assert.DoesNotContain("No results yet.", string.Concat(Enumerable.Range(0, Height).Select(screen.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void Opening_the_built_in_tab_again_from_the_open_list_selects_it_and_adds_no_second_tab_or_view()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => Press(Key.N.WithCtrl),
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))));

        Assert.Equal(3, _window.Workspace.SelectedConnectionTab!.Tabs.Count);
        Assert.Equal(1, _window.Workspace.SelectedConnectionTab.SelectedIndex);
        Assert.Single(_views);
    }

    [Fact]
    public void Ctrl_F4_closes_the_built_in_tab_without_a_question_and_shuts_its_view_down_once()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => Press(Key.F4.WithCtrl));

        Assert.Single(_window.Workspace.SelectedConnectionTab!.Tabs);
        Assert.Equal(1, _views[0].Shutdowns);
        Assert.Equal(0, _window.Workspace.SelectedConnectionTab.SelectedIndex);
        Assert.Equal(0, _views[0].Refreshes);
    }

    [Fact]
    public void F5_on_the_built_in_tab_runs_nothing_and_says_nothing()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => Press(Key.F5));

        Assert.Null(_window.Workspace.SelectedQueryTab);
        Assert.Null(_window.Message);
        Assert.Single(_window.Workspace.SelectedConnectionTab!.QueryTabs);
    }

    [Fact]
    public void The_built_in_views_hints_come_first_on_the_hints_row_and_its_commands_come_first_in_the_palette()
    {
        string drawn = string.Empty;
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () =>
            {
                using var watch = new PaletteWatch(_app, (_, text) => drawn = text());
                Press(CommandPalette.OpenKey);
                watch.Finish();
            });

        Assert.StartsWith("F7 Test  ^O Connect  ^N New  Alt+T Open", screens[^1].Text(HintsRow), StringComparison.Ordinal);
        Assert.Contains("Test command", drawn, StringComparison.Ordinal);
        Assert.True(drawn.IndexOf("Test command", StringComparison.Ordinal) < drawn.IndexOf("Connections", StringComparison.Ordinal));

        // The window's Refresh schema has the key of the view's Test refresh, so the palette lists only the view's.
        Assert.Contains("Test refresh", drawn, StringComparison.Ordinal);
        Assert.DoesNotContain("Refresh schema", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void Alt_R_on_the_built_in_tab_calls_its_views_RefreshData()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => Press(Key.R.WithAlt));

        Assert.Equal(1, _views[0].Refreshes);
    }

    [Fact]
    public void Closing_the_connection_shuts_its_built_in_views_down()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => _offersTestTab = true,
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => Press(Key.F4.WithCtrl.WithShift));

        Assert.Empty(_window.Workspace.ConnectionTabs);
        Assert.Equal(1, _views[0].Shutdowns);
    }

    [Fact]
    public void A_built_in_tab_opens_a_query_tab_with_generated_text_after_its_tab_unmodified_and_the_editor_shows_it()
    {
        _offersTestTab = true;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => PressAndPlay(Key.T.WithAlt, PlayerStep.On<QueryListDialog>(_ => Press(Key.Enter))),
            () => _views[0].OpenQuery("select customers", "select 1"));

        ConnectionTab connection = _window.Workspace.SelectedConnectionTab!;
        QueryTab query = _window.Workspace.SelectedQueryTab!;
        Assert.Equal(["Tables and views", "select customers"], connection.Tabs.Select(tab => tab.Title).ToList());
        Assert.Equal(1, connection.SelectedIndex);
        Assert.Equal("select customers", query.Title);
        Assert.Equal("select 1", query.Text);
        Assert.False(query.IsModified);
        Assert.Equal("select 1", _window.EditorFor(query)!.Text);
        Assert.True(_window.EditorFor(query)!.HasFocus);
    }

    /// <summary>Runs the window in the application's loop at the test size, with the steps after the first draw.</summary>
    [Fact]
    public void Ctrl_F_in_the_query_editor_searches_its_text_and_F3_moves_between_the_matches_on_the_row_above_the_hints()
    {
        int selected = -1;
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "one two one",
            () =>
            {
                _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.CaretOffset = 0;
                Press(Key.F.WithCtrl);
            },
            () => TypeText("one"),
            () => Press(Key.F3),
            () => selected = _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.SelectionStart);

        Assert.Contains("^F Find", screens[3].Text(HintsRow), StringComparison.Ordinal);
        Assert.StartsWith("Find: one", screens[5].Text(HintsRow - 1), StringComparison.Ordinal);
        Assert.Contains("1 of 2", screens[5].Text(HintsRow - 1), StringComparison.Ordinal);
        Assert.Contains("2 of 2", screens[6].Text(HintsRow - 1), StringComparison.Ordinal);
        Assert.Equal(8, selected);
        Assert.False(_window.Search.IsOpen);
    }

    [Fact]
    public void Ctrl_F_in_the_query_editor_shows_the_search_keys_on_the_hints_row_and_Enter_brings_the_editor_hints_back()
    {
        List<TerminalScreen> screens = Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "one two one",
            () => Press(Key.F.WithCtrl),
            () => Press(Key.Enter));

        Assert.StartsWith("Alt+C Case  Alt+W Word  Alt+R Regex", screens[4].Text(HintsRow), StringComparison.Ordinal);
        Assert.Equal(screens[3].Text(HintsRow), screens[5].Text(HintsRow));
    }

    [Fact]
    public void Esc_in_the_query_editor_closes_its_text_search_after_the_focus_is_back_in_the_editor()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "one two",
            () => Press(Key.F.WithCtrl),
            () => Press(Key.Enter),
            () => Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus),
            () => Press(Key.Esc),
            () =>
            {
                Assert.False(_window.TextSearch.IsOpen);
                Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.HasFocus);
            });
    }

    [Fact]
    public void Ctrl_F_in_the_query_editor_closes_the_completion_popup_and_Esc_closes_the_popup_before_the_bar()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => TypeText("se"),
            () => Press(Key.F.WithCtrl),
            () => Assert.False(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Completion.IsOpen),
            () => Press(Key.Enter),
            () => Press(Key.Space.WithCtrl),
            () => Assert.True(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Completion.IsOpen),
            () => Press(Key.Esc),
            () =>
            {
                Assert.False(_window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Completion.IsOpen);
                Assert.True(_window.TextSearch.IsOpen);
            },
            () => Press(Key.Esc),
            () => Assert.False(_window.TextSearch.IsOpen));
    }

    [Fact]
    public void Selecting_another_query_tab_closes_the_text_search()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "one",
            () => Press(Key.N.WithCtrl),
            () => Press(Key.F.WithCtrl),
            () => Press(Key.Enter),
            () => Assert.True(_window.TextSearch.IsOpen),
            () => Press(Key.PageUp.WithCtrl),
            () =>
            {
                Assert.False(_window.TextSearch.IsOpen);
            });
    }

    [Fact]
    public void Only_one_search_bar_is_open_and_each_keeps_its_own_last_query()
    {
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "one two",
            () => Press(Key.F.WithCtrl),
            () => TypeText("one"),
            () => _window.Search.Open(focusBar: false),
            () =>
            {
                Assert.False(_window.TextSearch.IsOpen);
                Assert.True(_window.Search.IsOpen);
                Assert.Equal(string.Empty, _window.Search.Bar.Query.Text);
                _window.TextSearch.Open(focusBar: false);
                Assert.False(_window.Search.IsOpen);
                Assert.True(_window.TextSearch.IsOpen);
                Assert.Equal("one", _window.TextSearch.Bar.Query.Text);
            });
    }

    [Fact]
    public void The_palette_lists_the_find_commands_with_the_query_editor_focused()
    {
        string drawn = string.Empty;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () =>
            {
                using var watch = new PaletteWatch(_app, (_, text) => drawn = text());
                Press(CommandPalette.OpenKey);
                watch.Finish();
            });

        Assert.Contains("Find next", drawn, StringComparison.Ordinal);
        Assert.Contains("Find previous", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void A_palette_command_from_the_text_search_field_runs_on_the_query_editor()
    {
        int selected = -1;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.Text = "one two one",
            () => _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.CaretOffset = 0,
            () => Press(Key.F.WithCtrl),
            () => TypeText("one"),
            () => ChooseInPalette("find next"),
            () => selected = _window.EditorFor(_window.Workspace.SelectedQueryTab!)!.SelectionStart);

        Assert.Equal(8, selected);
    }

    [Fact]
    public void Ctrl_F_on_a_built_in_tab_does_not_open_the_text_search()
    {
        _offersTestTab = true;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.F.WithCtrl),
            () =>
            {
                Assert.NotNull(_window.Workspace.SelectedBuiltInTab);
                Assert.False(_window.TextSearch.IsOpen);
            });
    }

    // Types the text into the focused view, one character at a time.
    private void TypeText(string text)
    {
        foreach (char c in text)
        {
            Press(new Key(c));
        }
    }

    [Fact]
    public void Alt_D_and_Ctrl_P_open_their_menus_from_the_query_editor_and_its_search_field_and_F10_opens_the_editors_menu()
    {
        bool contextMenu = false;
        Run(
            () => _window.OpenConnection(WorkspaceTests.Spec("alpha")),
            () => Press(Key.N.WithCtrl),
            () => PressAndPlay(Key.D.WithAlt, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.Palette(_ => Press(Key.P.WithCtrl))),
            () => Press(Key.F.WithCtrl),
            () => PressAndPlay(Key.D.WithAlt, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => PressAndPlay(Key.P.WithCtrl, PlayerStep.Palette(_ => Press(Key.Esc))),
            () => Press(Key.Esc),
            () => Press(Key.Esc),
            () =>
            {
                QueryEditor editor = _window.EditorFor(_window.Workspace.SelectedQueryTab!)!;
                editor.SetFocus();
                Press(Key.F10);
                contextMenu = editor.ContextMenu!.Visible;
                Assert.Equal(string.Empty, editor.Text);
                Press(Key.Esc);
            });

        Assert.True(contextMenu);
    }

    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

    // Makes the view of a built-in tab for the tests, and keeps it for the assertions.
    private CountingTabView CreateView(BuiltInTabContext context)
    {
        var view = new CountingTabView(context);
        _views.Add(view);
        return view;
    }

    // Plays the steps in the dialogs that the key opens; the key returns when they have all run, and the steps' failures are rethrown.
    private void PressAndPlay(Key key, params PlayerStep[] steps)
    {
        using var player = new DialogPlayer(_app, null, steps);
        player.Start();
        Press(key);
        player.Finish();
    }

    /// <summary>Presses a key through the application's keyboard, as the terminal does.</summary>
    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    /// <summary>Presses the button of a dialog with a result with the label, as the user does.</summary>
    private static void Choose<T>(Dialog<T> dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

    /// <summary>The titles of the query tabs of the selected connection.</summary>
    private List<string> Titles() => _window.Workspace.SelectedConnectionTab!.QueryTabs.Select(query => query.Title).ToList();

    /// <summary>Clicks a column of a row of the screen with the real input pipeline.</summary>
    private void MiddleClickTab(string title)
    {
        int column = DrawnRowText(0).IndexOf(title, StringComparison.Ordinal);
        Assert.True(column >= 0);
        _app.InjectSequence([new MouseInjectionEvent(new Mouse { Flags = MouseFlags.MiddleButtonClicked, ScreenPosition = new(column + 1, 0) })]);
    }

    private void RightClick(int column, int row) => _app.InjectSequence([new MouseInjectionEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(column, row) })]);

    private void Click(int column, int row) => _app.InjectSequence(InputInjectionExtensions.LeftButtonClick(new(column, row)));

    /// <summary>Clicks the first character of a hint on the hints row.</summary>
    private void ClickHint(string label)
    {
        int column = TerminalScreenText().IndexOf(label, StringComparison.Ordinal);
        Assert.True(column >= 0, $"'{label}' is not on the hints row");
        Click(column, HintsRow);
    }

    /// <summary>The text of the hints row as drawn now.</summary>
    private string TerminalScreenText() => DrawnRowText(HintsRow);

    /// <summary>The text of a row as drawn now, with the trailing spaces kept. Lays out and draws first.</summary>
    private string DrawnRowText(int row)
    {
        _app.LayoutAndDraw();
        var driver = _app.Driver!;
        var text = new StringBuilder();
        for (int c = 0; c < Width; c++)
        {
            text.Append(driver.Contents![row, c].Grapheme);
        }

        return text.ToString();
    }

    /// <summary>The first row drawn now whose text contains <paramref name="text"/>, or -1.</summary>
    private int FindDrawnRow(string text)
    {
        for (int row = 0; row < Height; row++)
        {
            if (DrawnRowText(row).Contains(text, StringComparison.Ordinal))
            {
                return row;
            }
        }

        return -1;
    }

    /// <summary>Opens the palette, types the filter into it and chooses the first command, as the user does.</summary>
    private void ChooseInPalette(string filter)
    {
        using var watch = new PaletteWatch(_app, (dialog, _) =>
        {
            FindTextField(dialog)!.Text = filter;
            Press(Key.Enter);
        });
        Press(CommandPalette.OpenKey);
        watch.Finish();
    }

    /// <summary>The first text field under the view, the palette's filter field.</summary>
    private static TextField? FindTextField(View view)
    {
        foreach (View child in view.SubViews)
        {
            if (child is TextField field)
            {
                return field;
            }

            if (FindTextField(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private HostedEditResult EditFile(IApplication app, string path, HostedEditorOptions options)
    {
        _edited.Add(path);
        return _editResult;
    }

    private (DbxConfig? Value, string? Error) Reload(string path)
    {
        _reloaded.Add(path);
        return _reloadResult;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _window.Dispose();
        _app.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // The view of a built-in tab for the tests: it has one key hint and one palette command, and it counts its refreshes and shut-downs.
    private sealed class CountingTabView(BuiltInTabContext context) : BuiltInTabView
    {
        private static readonly IReadOnlyList<PaletteCommand> Commands =
            [new PaletteCommand("Test command", Key.F7, "F7"), new PaletteCommand("Test refresh", Key.R.WithAlt, "Alt+R")];

        /// <summary>How many times the data was loaded again.</summary>
        public int Refreshes { get; private set; }

        /// <summary>How many times the view was shut down.</summary>
        public int Shutdowns { get; private set; }

        /// <summary>Asks the window for a query tab with generated text, as the view's statements do.</summary>
        /// <param name="title">The title of the tab.</param>
        /// <param name="text">The text of the tab.</param>
        public void OpenQuery(string title, string text) => context.OpenQuery(title, text);

        /// <inheritdoc/>
        public override Hint? Hints => KeyHints.Bound(Key.F7, "F7 Test");

        /// <inheritdoc/>
        public override IReadOnlyList<PaletteCommand> PaletteCommands => Commands;

        /// <inheritdoc/>
        public override void RefreshData() => Refreshes++;

        /// <inheritdoc/>
        public override void Shutdown() => Shutdowns++;
    }

    /// <summary>
    /// Answers a message box: when a dialog with the title opens, it records the message and the default button, presses the button named
    /// <paramref name="answer"/> and the dialog closes. <see cref="Finish"/> fails the test when no such dialog opened.
    /// </summary>
    private sealed class DialogWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly string _title;
        private readonly object? _timer;
        private ExceptionDispatchInfo? _failure;

        /// <summary>Creates the watch and starts it. It runs until it has seen a dialog with the title, or it is disposed.</summary>
        /// <param name="app">The application the dialog runs in.</param>
        /// <param name="title">The title of the dialog.</param>
        /// <param name="answer">The button to press, by its text without the mnemonic.</param>
        public DialogWatch(IApplication app, string title, string answer)
        {
            _app = app;
            _title = title;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (Opened || app.TopRunnableView is not Dialog dialog || dialog.Title != title)
                {
                    return !Opened;
                }

                Opened = true;
                try
                {
                    Message = dialog.Text;
                    DefaultButton = dialog.Buttons.FirstOrDefault(button => button.IsDefault)?.Text.TrimStart('_');
                    dialog.Buttons.Single(button => button.Text.TrimStart('_') == answer).InvokeCommand(Command.Accept);
                }
                catch (Exception ex)
                {
                    _failure = ExceptionDispatchInfo.Capture(ex);
                }

                return false;
            });
        }

        /// <summary>Whether the dialog opened.</summary>
        public bool Opened { get; private set; }

        /// <summary>The text of the dialog's labels: its message.</summary>
        public string? Message { get; private set; }

        /// <summary>The text of the dialog's default button, without the mnemonic.</summary>
        public string? DefaultButton { get; private set; }

        /// <summary>Stops the watch, rethrows what it failed with, and asserts that the dialog opened.</summary>
        public void Finish()
        {
            Dispose();
            _failure?.Throw();
            Assert.True(Opened, $"the dialog '{_title}' did not open");
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }

        private static IEnumerable<string> LabelTexts(View view)
        {
            foreach (View child in view.SubViews)
            {
                if (child is Label label)
                {
                    yield return label.Text;
                }

                foreach (string text in LabelTexts(child))
                {
                    yield return text;
                }
            }
        }
    }

    /// <summary>
    /// Watches for the command palette. When it opens, the action runs with the dialog and a reader of the drawn text. Then Esc closes it, unless
    /// the action has closed it already. <see cref="Finish"/> rethrows what the action failed with, and fails the test when the palette did not
    /// open or is still open.
    /// </summary>
    private sealed class PaletteWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;
        private bool _opened;
        private ExceptionDispatchInfo? _failure;

        public PaletteWatch(IApplication app, Action<Dialog<int?>, Func<string>> whileOpen)
        {
            _app = app;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (_opened || app.TopRunnableView is not CommandPaletteDialog dialog)
                {
                    return true;
                }

                _opened = true;
                try
                {
                    whileOpen(dialog, () => DrawnText(app));
                }
                catch (Exception ex)
                {
                    _failure = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    if (app.TopRunnableView == dialog)
                    {
                        app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                    }

                    if (app.TopRunnableView == dialog)
                    {
                        app.RequestStop(dialog);
                    }
                }

                return false;
            });
        }

        /// <summary>Stops the watch, rethrows what it failed with, and asserts that the palette opened and is closed.</summary>
        public void Finish()
        {
            Dispose();
            _failure?.Throw();
            Assert.True(_opened, "the command palette did not open");
            Assert.False(_app.TopRunnableView is CommandPaletteDialog, "the command palette was left open");
        }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }

        // The text the driver draws, row by row, after a layout and a draw.
        private static string DrawnText(IApplication app)
        {
            app.LayoutAndDraw();
            var driver = app.Driver!;
            var text = new StringBuilder();
            for (int r = 0; r < Height; r++)
            {
                for (int c = 0; c < Width; c++)
                {
                    text.Append(driver.Contents![r, c].Grapheme);
                }

                text.Append('\n');
            }

            return text.ToString();
        }
    }
}
