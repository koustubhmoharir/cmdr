using System.Globalization;
using Dbx.Core.Activity;
using Dbx.Core.Config;
using Dbx.Core.Connections;
using Dbx.Core.Providers;
using Dbx.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The pure parts of the Activity tab: the cells, the durations and times, the status row, and the grid's dim cells.
/// </summary>
public sealed class ActivityRowsTests
{
    private static readonly DateTimeOffset Started = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(59, "00:59")]
    [InlineData(61, "01:01")]
    [InlineData(3_599, "59:59")]
    [InlineData(3_600, "01:00:00")]
    [InlineData(86_399, "23:59:59")]
    [InlineData(86_400, "1.00:00:00")]
    [InlineData(90_061, "1.01:01:01")]
    public void Running_for_is_compact_from_seconds_to_days(int seconds, string expected)
    {
        Assert.Equal(expected, ActivityRows.RunningFor(TimeSpan.FromSeconds(seconds)));
    }

    [Fact]
    public void A_negative_running_time_reads_as_none()
    {
        Assert.Equal("00:00", ActivityRows.RunningFor(TimeSpan.FromSeconds(-4)));
    }

    [Fact]
    public void Started_is_local_time_to_the_second()
    {
        Assert.Equal(Started.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), ActivityRows.Started(Started));
    }

    [Fact]
    public void Blocked_by_is_a_comma_list_and_empty_for_none()
    {
        Assert.Equal("101, 205", ActivityRows.BlockedBy([101, 205]));
        Assert.Equal(string.Empty, ActivityRows.BlockedBy([]));
    }

    [Fact]
    public void Cells_with_no_value_are_dim_and_the_others_are_not()
    {
        var idle = new SessionActivity(7, null, "app", null, null, ActivityState.Idle, "idle", null, [], null, null, null, false);
        IReadOnlyList<ActivityCell> cells = ActivityRows.Cells(new ActivityRow(idle, string.Empty));

        Assert.Equal(ActivityRows.Headers.Count, cells.Count);
        Assert.Equal(new ActivityCell("7", false), cells[ActivityRows.SessionColumn]);
        Assert.Equal("idle", cells[6].Text);
        Assert.False(cells[6].Dim);
        Assert.True(cells[1].Dim, "an empty Tab column is dim");
        Assert.True(cells[2].Dim, "a null database is dim");
        Assert.True(cells[7].Dim, "a null wait is dim");
        Assert.True(cells[8].Dim, "no blockers is dim");
        Assert.True(cells[9].Dim, "a null elapsed time is dim");
        Assert.True(cells[10].Dim, "a null start is dim");
        Assert.True(cells[ActivityRows.QueryColumn].Dim, "a null query is dim");
    }

    [Fact]
    public void The_grid_data_draws_the_dim_cells_dim_and_reads_the_full_query()
    {
        var session = new SessionActivity(9, "sales", "app", "10.0.0.7", "psql", ActivityState.Running, "active", "Lock: x", [4], TimeSpan.FromSeconds(3), Started, "select\n 1", false);
        var data = new ActivityGridData([new ActivityRow(session, "Query 1")]);

        Assert.Equal(GridCellStyle.Normal, data.Style(0, 2));
        Assert.Equal(GridCellStyle.Normal, data.Style(0, 1));
        Assert.Equal("4", data.CellText(0, 8));
        Assert.Equal("Query 1", data.CellText(0, 1));
        Assert.Equal("select 1", data.CellText(0, ActivityRows.QueryColumn));
        Assert.Equal("select\n 1", data.FullText(0, ActivityRows.QueryColumn));
        Assert.True(data.IsRightAligned(0));
        Assert.False(data.IsRightAligned(1));
    }

    [Fact]
    public void Status_reads_the_counts_the_time_the_flags_and_the_texts_in_order()
    {
        var updated = new DateTimeOffset(2026, 12, 11, 9, 30, 5, TimeSpan.Zero);
        string text = ActivityRows.StatusText(new ActivityStatus(
            Shown: 2,
            Total: 5,
            Updated: updated,
            Loading: true,
            Paused: true,
            Visibility: ActivityVisibility.OwnSessionsOnly,
            Notice: "Session 3 killed.",
            Error: "could not read"));

        string time = updated.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        Assert.Equal(
            $"2 of 5 sessions · updated {time} · paused · refreshing… · VIEW SERVER STATE is needed to list the sessions: without it SQL Server shows none but dbx's own. · Session 3 killed. · could not read",
            text);
    }

    [Fact]
    public void Status_before_the_first_load_says_it_loads_or_has_not_loaded()
    {
        Assert.Equal("Loading sessions", ActivityRows.StatusText(new ActivityStatus(0, 0, null, true, false, null, null, null)));
        Assert.Equal(
            "Sessions not loaded · could not connect",
            ActivityRows.StatusText(new ActivityStatus(0, 0, null, false, false, null, null, "could not connect")));
    }

    [Fact]
    public void Visibility_notes_are_only_for_what_is_missing()
    {
        Assert.Null(ActivityRows.VisibilityNote(ActivityVisibility.Full));
        Assert.Null(ActivityRows.VisibilityNote(null));
        Assert.Equal("VIEW SERVER STATE is needed to list the sessions: without it SQL Server shows none but dbx's own.", ActivityRows.VisibilityNote(ActivityVisibility.OwnSessionsOnly));
        Assert.Equal("Other users' queries are hidden: pg_read_all_stats is needed.", ActivityRows.VisibilityNote(ActivityVisibility.OthersQueriesHidden));
    }

    [Fact]
    public void A_snippet_is_the_one_line_text_cut_with_an_ellipsis()
    {
        Assert.Equal("select a, b from t", ActivityRows.Snippet("select a,\n  b\nfrom t", 60));
        Assert.Equal("select…", ActivityRows.Snippet("select a from t", 6));
        Assert.Equal(string.Empty, ActivityRows.Snippet(null, 60));
    }

    [Fact]
    public void The_full_text_of_a_cell_is_the_whole_query_in_its_column_and_the_cell_text_elsewhere()
    {
        var session = new SessionActivity(9, "sales", null, null, null, ActivityState.Running, "active", null, [], TimeSpan.Zero, null, "select\n1", false);
        var row = new ActivityRow(session, string.Empty);

        Assert.Equal("select\n1", ActivityRows.FullText(row, ActivityRows.QueryColumn));
        Assert.Equal("sales", ActivityRows.FullText(row, 2));
    }
}

/// <summary>
/// The Activity tab in the main window with the fake activity loader and the fake query runners: the rows, the database box and the search, the
/// keys of the grid, the refresh, the stops, the copies, the value viewer, the owner tabs, and the hints. The window is wide enough for every column.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ActivityViewTests : IDisposable
{
    private const int Width = 220;
    private const int Height = 24;

    // The grid's header is the row below the database box and the search (the first row of the built-in tab, below the top row and the rule); the
    // status row is the last row of the tab, and the hints the last row of the window.
    private const int HeaderRow = 3;
    private const int StatusRow = Height - 2;
    private const int HintsRow = Height - 1;

    private static readonly DateTimeOffset Started = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly FakeActivityLoader _loader = new();
    private readonly FakeCatalogLoader _catalog = new();
    private readonly FakeQueryRunnerFactory _runners = new();
    private readonly List<ActivityView> _views = [];
    private readonly List<string> _written = [];
    private readonly MainWindow _window;
    private bool _disposed;

    public ActivityViewTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "dbx.json");
        File.WriteAllText(_path, "{}");

        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _window = new MainWindow(
            _app,
            Config(
                ("alpha", "Npgsql", "Host=postgres;Database=alpha"),
                ("beta", "Npgsql", "Host=postgres;Database=beta"),
                ("gamma", "Npgsql", "Host=elsewhere;Database=gamma"),
                ("sqlalpha", "Microsoft.Data.SqlClient", "Server=sqlhost;Database=sales")),
            schemas: _ => new FakeSchemaLoader(),
            catalogs: _ => _catalog,
            runners: _ => _runners,
            writeRaw: sequence => _written.Add(sequence),
            builtInTabs: Tracked,
            activities: _ => _loader);
    }

    /// <summary>The view of the last Activity tab made.</summary>
    private ActivityView View => _views[^1];

    /// <summary>The connection of the given name in the window's configuration.</summary>
    private ConnectionSpec Spec(string name) => _window.Config.Connections.Single(connection => connection.Name == name);

    // The steps that open the connection and its Activity tab from the Open list: the second entry, after Tables and views.
    private Action[] OpenActivityOf(string name) => [() => _window.OpenConnection(Spec(name)), .. OpenActivityHere()];

    // The step that opens the Activity tab in the selected connection tab, from the Open list.
    private Action[] OpenActivityHere() =>
    [
        () => PressAndPlay(Key.P.WithCtrl, PlayerStep.On<QueryListDialog>(_ =>
        {
            Press(Key.CursorDown);
            Press(Key.Enter);
        })),
    ];

    // The steps that open a new query tab of the selected connection, type a text into it and run it. The fake runner of the tab is the first one.
    private Action[] RunQueryIn(string name, string text) =>
    [
        () => _window.OpenConnection(Spec(name)),
        () => Press(Key.N.WithCtrl),
        () => Type(text),
        () => Press(Key.F5),
    ];

    private static SessionActivity Blocked() => ActivityFixtures.Session(
        103, "sales", "app", ActivityState.Running, "active", TimeSpan.FromSeconds(185), Started.AddSeconds(5), "select *\n  from orders", "Lock: transactionid", 101);

    private static SessionActivity Blocker() => ActivityFixtures.Session(
        101, "sales", "app", ActivityState.Running, "active", TimeSpan.FromSeconds(61), Started, "select pg_sleep(60)");

    private static SessionActivity IdleInTransaction() => ActivityFixtures.Session(
        102, "reports", "app", ActivityState.IdleInTransaction, "idle in transaction", TimeSpan.FromMinutes(5), Started.AddMinutes(-1), "update orders set total = 0");

    private static SessionActivity Idle() => ActivityFixtures.Session(
        104, "sales", "reader", ActivityState.Idle, "idle", TimeSpan.FromHours(1), Started.AddHours(-1), "select 1");

    // The four sessions in the order of the view: the running ones, longest first (103, then 101); the transaction (102); the idle one (104).
    private static SessionActivity[] Four() => [Blocker(), Idle(), IdleInTransaction(), Blocked()];

    [Fact]
    public void The_Activity_tab_is_offered_only_for_a_provider_with_an_activity_view()
    {
        var other = new ProviderInfo("Example.Other", "Other", [], null, KnownProviders.SqlServer.Factory);

        Assert.Equal(["Tables and views", "Activity"], BuiltInTabs.For(KnownProviders.PostgreSql).Select(definition => definition.Kind.Name));
        Assert.Equal(["Tables and views", "Activity"], BuiltInTabs.For(KnownProviders.SqlServer).Select(definition => definition.Kind.Name));
        Assert.Equal(["Tables and views"], BuiltInTabs.For(other).Select(definition => definition.Kind.Name));
    }

    [Fact]
    public void The_rows_are_in_the_order_of_the_view_with_the_formatted_columns()
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
        ]);

        TerminalScreen screen = screens[^1];
        int first = screen.RowOf("select * from orders");
        int second = screen.RowOf("select pg_sleep(60)");
        int third = screen.RowOf("update orders set total");
        int fourth = screen.RowOf("select 1");
        Assert.True(first < second && second < third && third < fourth);
        Assert.Equal(HeaderRow, screen.RowOf("Blocked by"));
        Assert.Contains("03:05", screen.Text(first), StringComparison.Ordinal);
        Assert.Contains("101", screen.Text(first), StringComparison.Ordinal);
        Assert.Contains("Lock: transactionid", screen.Text(first), StringComparison.Ordinal);
        Assert.Contains("01:01", screen.Text(second), StringComparison.Ordinal);
        Assert.Contains(ActivityRows.Started(Started), screen.Text(second), StringComparison.Ordinal);
        Assert.Contains("01:00:00", screen.Text(fourth), StringComparison.Ordinal);
        Assert.StartsWith("4 of 4 sessions · updated ", screen.Text(StatusRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_database_box_lists_all_databases_and_picking_one_filters_the_rows()
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => View.DatabaseBox.SetFocus(),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.Enter),
        ]);

        Assert.Equal("reports", View.DatabaseBox.Label);
        Assert.Equal([102], View.Rows.Select(row => row.Session.SessionId));
        Assert.StartsWith("1 of 4 sessions", screens[^1].Text(StatusRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_chosen_database_stays_chosen_across_a_refresh_while_it_is_listed()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => View.DatabaseBox.Choose(2),
            () => Press(Key.R.WithAlt),
            () => _loader.Loads[1].Complete([Blocker(), Blocked(), Idle(), IdleInTransaction()]),
        ]);

        Assert.Equal("sales", View.DatabaseBox.Label);
        Assert.Equal([103, 101, 104], View.Rows.Select(row => row.Session.SessionId));
    }

    [Fact]
    public void The_chosen_database_falls_back_to_all_when_a_refresh_no_longer_lists_it()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => View.DatabaseBox.Choose(2),
            () => Press(Key.R.WithAlt),
            () => _loader.Loads[1].Complete([IdleInTransaction()]),
        ]);

        Assert.Equal("All databases", View.DatabaseBox.Label);
        Assert.Equal([102], View.Rows.Select(row => row.Session.SessionId));
    }

    [Fact]
    public void Search_words_must_all_be_in_the_query_ignoring_case()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => View.SearchBox.SetFocus(),
            () => Type("ORDERS"),
        ]);
        Assert.Equal([103, 102], View.Rows.Select(row => row.Session.SessionId));

        Run([
            () => Type(" set"),
        ]);
        Assert.Equal([102], View.Rows.Select(row => row.Session.SessionId));
    }

    [Fact]
    public void Typing_in_the_grid_goes_to_the_search_field()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Type("orders"),
        ]);

        Assert.Equal("orders", View.SearchBox.Text);
        Assert.True(View.SearchBox.HasFocus);
    }

    [Fact]
    public void Tab_goes_round_the_box_the_search_and_the_grid_and_Down_from_the_search_goes_to_the_grid()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Assert.True(View.Pane.HasFocus),
            () => Press(Key.Tab),
            () => Assert.True(View.DatabaseBox.HasFocus),
            () => Press(Key.Tab),
            () => Assert.True(View.SearchBox.HasFocus),
            () => Press(Key.CursorDown),
            () => Assert.True(View.Pane.HasFocus),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(View.SearchBox.HasFocus),
        ]);
    }

    [Fact]
    public void The_grid_cursor_is_active_only_while_its_pane_has_the_focus()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Assert.True(View.Pane.HasFocus),
            () => Assert.True(View.Grid.Active, "the grid's pane has the focus, so the cursor is active"),
            () => Press(Key.Tab),
            () => Press(Key.Tab),
            () => Assert.True(View.SearchBox.HasFocus),
            () => Assert.False(View.Grid.Active, "the search field has the focus, so the cursor is inactive"),
            () => Press(Key.CursorDown),
            () => Assert.True(View.Pane.HasFocus),
            () => Assert.True(View.Grid.Active, "Down from the search field gives the pane the focus again"),
        ]);
    }

    [Fact]
    public void The_refresh_loads_every_tick_while_shown_and_skips_a_tick_while_a_load_runs()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Assert.True(View.Tick()),
            () => Assert.Equal(2, _loader.Loads.Count),
            () => Assert.True(View.Tick()),
            () => Assert.True(_loader.Loads.Count == 2, "a tick while a load runs is skipped"),
            () => _loader.Loads[1].Complete(Four()),
            () => Assert.True(View.Tick()),
            () => Assert.Equal(3, _loader.Loads.Count),
        ]);
    }

    [Fact]
    public void Alt_P_pauses_the_refresh_and_shows_paused_until_it_resumes()
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Press(Key.P.WithAlt),
            () => Assert.True(View.Tick()),
            () => Assert.Single(_loader.Loads),
        ]);

        Assert.True(View.Paused);
        Assert.Contains("paused", screens[^1].Text(StatusRow), StringComparison.Ordinal);

        Run([
            () => Press(Key.P.WithAlt),
            () => Assert.False(View.Paused),
            () => Assert.True(View.Tick()),
            () => Assert.Equal(2, _loader.Loads.Count),
        ]);
    }

    [Fact]
    public void The_refresh_does_not_load_while_another_tab_is_shown()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Press(Key.N.WithCtrl),
            () => Assert.True(View.Tick()),
        ]);

        Assert.Single(_loader.Loads);
    }

    [Fact]
    public void A_load_that_the_view_cancelled_is_dropped_when_it_completes_late()
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => Press(Key.R.WithAlt),
            () => Assert.True(_loader.Loads[0].Token.IsCancellationRequested),
            () => _loader.Loads[0].Complete([Blocker()]),
            () => { },
            () => Assert.Empty(View.Rows),
            () => _loader.Loads[1].Complete(Four()),
        ]);

        Assert.Equal(2, _loader.Loads.Count);
        Assert.Equal(4, View.Rows.Count);
        Assert.StartsWith("4 of 4 sessions", screens[^1].Text(StatusRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_cursor_stays_on_its_session_when_a_refresh_changes_the_order()
    {
        // Running 10 s (201) and 20 s (202): 202 is first. A refresh adds 203 at 300 s, which puts 203 first and 201 last.
        var slower = ActivityFixtures.Session(201, "sales", "app", ActivityState.Running, "active", TimeSpan.FromSeconds(10), Started, "select 1");
        var longer = ActivityFixtures.Session(202, "sales", "app", ActivityState.Running, "active", TimeSpan.FromSeconds(20), Started, "select 2");
        var longest = ActivityFixtures.Session(203, "sales", "app", ActivityState.Running, "active", TimeSpan.FromSeconds(300), Started, "select 3");

        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete([slower, longer]),
            () => Assert.Equal(202, View.Rows[View.CursorRow].Session.SessionId),
            () => Press(Key.CursorDown),
            () => Assert.Equal(201, View.Rows[View.CursorRow].Session.SessionId),
            () => Press(Key.R.WithAlt),
            () => _loader.Loads[1].Complete([longest, longer, slower]),
        ]);

        Assert.Equal([203, 202, 201], View.Rows.Select(row => row.Session.SessionId));
        Assert.Equal(2, View.CursorRow);
        Assert.Equal(201, View.Rows[View.CursorRow].Session.SessionId);
    }

    [Fact]
    public void A_failed_load_shows_its_error_and_the_next_load_clears_it()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Fail("could not read the sessions"),
        ]);
        Assert.Contains("could not read the sessions", View.StatusLine, StringComparison.Ordinal);

        Run([
            () => View.Tick(),
            () => _loader.Loads[1].Complete(Four()),
        ]);
        Assert.DoesNotContain("could not read", View.StatusLine, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ActivityVisibility.OwnSessionsOnly, "VIEW SERVER STATE is needed to list the sessions: without it SQL Server shows none but dbx's own.")]
    [InlineData(ActivityVisibility.OthersQueriesHidden, "Other users' queries are hidden: pg_read_all_stats is needed.")]
    public void The_visibility_note_says_what_the_login_cannot_see(ActivityVisibility visibility, string note)
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four(), visibility),
        ]);

        Assert.Contains(note, screens[^1].Text(StatusRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_C_on_PostgreSQL_opens_the_menu_and_Enter_cancels_the_query_of_the_row_and_refreshes()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Press(Key.C.WithCtrl),
            () => Press(Key.Enter),
        ]);

        Assert.Single(_loader.Stops);
        Assert.True(_loader.Stops[0].Cancel);
        Assert.Equal(103, _loader.Stops[0].SessionId);

        List<TerminalScreen> screens = Run([
            () => _loader.Stops[0].Complete(StopOutcome.Done()),
            () => { },
        ]);

        Assert.Contains("Session 103: query cancelled.", screens[^1].Text(StatusRow), StringComparison.Ordinal);
        Assert.Equal(2, _loader.Loads.Count);
    }

    [Fact]
    public void Ctrl_C_then_Kill_session_asks_first_and_Kill_ends_the_session()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Press(Key.C.WithCtrl),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.Enter, PlayerStep.Titled("Kill session", message =>
            {
                Assert.Contains("103", message.Text, StringComparison.Ordinal);
                Assert.Contains("select *", message.Text, StringComparison.Ordinal);
                Assert.Equal("Kill", message.Buttons.First(button => button.IsDefault).Text.TrimStart('_'));
                Choose(message, "Kill");
            })),
        ]);

        Assert.Single(_loader.Stops);
        Assert.False(_loader.Stops[0].Cancel);
        Assert.Equal(103, _loader.Stops[0].SessionId);
    }

    [Fact]
    public void Declining_the_kill_or_pressing_Esc_in_the_menu_stops_nothing()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Press(Key.C.WithCtrl),
            () => Press(Key.Esc),
        ]);
        Assert.Empty(_loader.Stops);

        Run([
            () => Press(Key.C.WithCtrl),
            () => Press(Key.CursorDown),
            () => PressAndPlay(Key.Enter, PlayerStep.Titled("Kill session", message => Choose(message, "Cancel"))),
        ]);
        Assert.Empty(_loader.Stops);
    }

    [Fact]
    public void Ctrl_C_on_SQL_Server_asks_first_and_Kill_ends_the_session()
    {
        _loader.CanCancel = false;
        Run([
            .. OpenActivityOf("sqlalpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => PressAndPlay(Key.C.WithCtrl, PlayerStep.Titled("Kill session", message => Choose(message, "Kill"))),
        ]);

        Assert.Single(_loader.Stops);
        Assert.False(_loader.Stops[0].Cancel);
        Assert.Equal(103, _loader.Stops[0].SessionId);
    }

    [Fact]
    public void A_refused_kill_shows_the_server_message_and_a_refresh_follows()
    {
        _loader.CanCancel = false;
        Run([
            .. OpenActivityOf("sqlalpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => PressAndPlay(Key.C.WithCtrl, PlayerStep.Titled("Kill session", message => Choose(message, "Kill"))),
            () => _loader.Stops[0].Complete(StopOutcome.NotAllowed("permission denied to kill session 103")),
            () => { },
        ]);

        Assert.Contains("Session 103: not allowed: permission denied to kill session 103", View.StatusLine, StringComparison.Ordinal);
        Assert.Equal(2, _loader.Loads.Count);
    }

    [Fact]
    public void Ctrl_C_with_no_row_says_so_and_the_next_key_clears_it()
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete([]),
            () => Press(Key.C.WithCtrl),
        ]);
        Assert.Contains("No session is selected.", screens[^1].Text(StatusRow), StringComparison.Ordinal);
        Assert.Empty(_loader.Stops);

        screens = Run([
            () => Press(Key.CursorDown),
        ]);
        Assert.DoesNotContain("No session is selected.", screens[^1].Text(StatusRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_Y_offers_the_copies_and_copies_the_chosen_text()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => Press(Key.Y.WithCtrl),
            () => Press(Key.Enter),
        ]);
        Assert.Contains(Osc52.Build("select *\n  from orders"), _written);

        Run([
            () => Press(Key.Y.WithCtrl),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown),
            () => Press(Key.Enter),
        ]);
        Assert.Contains(Osc52.Build("103"), _written);
    }

    [Fact]
    public void Enter_opens_the_full_query_in_the_value_viewer()
    {
        string? shown = null;
        Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
            () => PressAndPlay(Key.Enter, PlayerStep.On<ValueDialog>(_ =>
            {
                TerminalScreen screen = Snapshot();
                shown = string.Join("\n", Enumerable.Range(0, Height).Select(screen.Text));
                Press(Key.Esc);
            })),
        ]);

        Assert.NotNull(shown);
        Assert.Contains("select *", shown, StringComparison.Ordinal);
        Assert.Contains("  from orders", shown, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_G_selects_the_query_tab_that_runs_the_session_and_the_tab_column_names_it()
    {
        TerminalScreen? drawn = null;
        Run([
            .. RunQueryIn("alpha", "select pg_sleep(60)"),
            () => _runners.Made[0].ServerSessionId = 103,
            .. OpenActivityHere(),
            () => _loader.Loads[^1].Complete(Four()),
            () => drawn = Snapshot(),
            () => Press(Key.G.WithCtrl),
        ]);

        Assert.NotNull(drawn);
        Assert.Contains("Query 1", drawn.Text(drawn.RowOf("select * from orders")), StringComparison.Ordinal);
        Assert.Equal("Query 1", View.Rows.Single(row => row.Session.SessionId == 103).Tab);
        Assert.Equal("Query 1", _window.Workspace.SelectedQueryTab?.Title);
        Assert.False(View.Visible);
    }

    [Fact]
    public void A_session_of_a_query_tab_in_another_connection_tab_on_the_same_server_is_labelled_with_the_connection()
    {
        Run([
            .. RunQueryIn("beta", "select pg_sleep(60)"),
            () => _runners.Made[0].ServerSessionId = 103,
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[^1].Complete(Four()),
        ]);

        Assert.Equal("beta ▸ Query 1", View.Rows.Single(row => row.Session.SessionId == 103).Tab);
    }

    [Fact]
    public void A_session_of_a_tab_on_another_server_is_not_owned_and_Ctrl_G_says_so()
    {
        Run([
            .. RunQueryIn("gamma", "select pg_sleep(60)"),
            () => _runners.Made[0].ServerSessionId = 103,
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[^1].Complete(Four()),
            () => Press(Key.G.WithCtrl),
        ]);

        Assert.Equal(string.Empty, View.Rows.Single(row => row.Session.SessionId == 103).Tab);
        Assert.Equal("Activity", _window.Workspace.SelectedBuiltInTab?.Kind.Name);
        Assert.Contains("Session 103 is not one of dbx's tabs.", View.StatusLine, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hints_and_the_palette_name_the_keys_of_the_tab()
    {
        List<TerminalScreen> screens = Run([
            .. OpenActivityOf("alpha"),
            () => _loader.Loads[0].Complete(Four()),
        ]);

        Assert.StartsWith("^C Stop  ^Y Copy  ^G Go to tab  Alt+P Pause", screens[^1].Text(HintsRow), StringComparison.Ordinal);
        Assert.Equal(
            ["Stop session…", "Copy…", "Go to tab", "Show query", "Pause refresh", "Refresh"],
            View.PaletteCommands.Select(command => command.Name));
    }

    [Fact]
    public void Shutdown_cancels_the_load_and_stops_the_refresh()
    {
        Run([
            .. OpenActivityOf("alpha"),
            () => View.Shutdown(),
            () => Assert.False(View.Tick()),
        ]);

        Assert.True(_loader.Loads[0].Token.IsCancellationRequested);
        Assert.Single(_loader.Loads);
    }

    // The view as the window made it: the Tracked definitions keep the views for the assertions.
    private IReadOnlyList<BuiltInTabDefinition> Tracked(ProviderInfo provider) =>
        BuiltInTabs.For(provider).Select(definition => definition with
        {
            Create = context => Track(definition.Create(context)),
        }).ToList();

    private BuiltInTabView Track(BuiltInTabView view)
    {
        if (view is ActivityView activity)
        {
            _views.Add(activity);
        }

        return view;
    }

    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

    /// <summary>The screen as it is drawn now, for a step that reads it in the middle of a run.</summary>
    private TerminalScreen Snapshot()
    {
        _app.LayoutAndDraw();
        return TerminalHarness.Capture(_app, Width, Height);
    }

    private static DbxConfig Config(params (string Name, string Provider, string ConnectionString)[] connections)
    {
        string entries = string.Join(",", connections.Select(connection =>
            $"\"{connection.Name}\": {{ \"provider\": \"{connection.Provider}\", \"connectionString\": \"{connection.ConnectionString}\" }}"));
        return DbxConfigFile.Parse(Path.Combine(Path.GetTempPath(), "dbx-tests", "dbx.json"), "{ \"connections\": { " + entries + " } }");
    }

    /// <summary>Presses a key through the application's keyboard, as the terminal does.</summary>
    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    /// <summary>Plays the steps in the dialogs that the key opens; the key returns when they have all run, and the steps' failures are rethrown.</summary>
    private void PressAndPlay(Key key, params PlayerStep[] steps)
    {
        using var player = new DialogPlayer(_app, null, steps);
        player.Start();
        Press(key);
        player.Finish();
    }

    /// <summary>Types the text into the focused view, one key at a time, as the terminal does.</summary>
    private void Type(string text)
    {
        foreach (char ch in text)
        {
            Press(new Key(ch));
        }
    }

    /// <summary>Presses a button of a message box by its label, as the user does.</summary>
    private static void Choose(Dialog dialog, string label) =>
        dialog.Buttons.Single(button => button.Text.TrimStart('_') == label).InvokeCommand(Command.Accept);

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
}
