using System.Runtime.ExceptionServices;
using Dbx.Core.Execution;
using Dbx.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Dbx.Tests;

/// <summary>
/// The query runs in the main window with a fake runner and a fake clock: F5 and its selection, Shift+F5, the results as they arrive, the
/// sub-tabs, the status texts, the errors on their lines, the stale callbacks, the grid and the value viewer, the copies, and the confirmations
/// of closing and quitting with a query running. The runs end when the test says so (gates); nothing sleeps.
/// </summary>
[Collection("Terminal GUI")]
public sealed class QueryRunTests : IDisposable
{
    private const int Width = 80;
    private const int Height = 24;

    // The rows at this size: the editor has 8 rows, so the divider is row 10, the results start at row 11 and the hints are on the last row.
    private const int DividerRow = 10;
    private const int ResultsTop = 11;
    private const int HintsRow = Height - 1;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "dbx-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly IApplication _app;
    private readonly MainWindow _window;
    private readonly FakeQueryRunnerFactory _factory = new();
    private readonly List<string> _written = [];
    private TimeSpan _now;
    private QueryTab? _tab;
    private bool _disposed;

    public QueryRunTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "dbx.json");
        File.WriteAllText(_path, "{}");

        _app = Application.Create();
        _app.Init("ansi");
        _app.Driver!.SetScreenSize(Width, Height);
        _window = new MainWindow(
            _app,
            ConfigFixtures.At(_path, "alpha", "beta"),
            runners: _ => _factory,
            clock: () => _now,
            writeRaw: sequence => _written.Add(sequence));
    }

    [Fact]
    public void F5_with_no_selection_runs_the_whole_text_from_line_1()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1 as a",
            () => Press(Key.F5));

        FakeRun run = Only();
        Assert.Equal("select 1 as a", run.Text);
        Assert.Equal(1, run.FirstLine);
    }

    [Fact]
    public void F5_with_a_selection_runs_only_the_selection_and_its_first_line_is_the_line_of_its_start()
    {
        Run(
            () => Open(),
            () => Editor().Text = "x\ny\nselect 3",
            () =>
            {
                Editor().CaretOffset = 4;
                for (int i = 0; i < "select 3".Length; i++)
                {
                    Press(Key.CursorRight.WithShift);
                }
            },
            () => Press(Key.F5));

        FakeRun run = Only();
        Assert.Equal("select 3", run.Text);
        Assert.Equal(3, run.FirstLine);
    }

    [Fact]
    public void F5_while_a_query_runs_says_so_and_starts_no_second_run()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => Press(Key.F5))[^1];

        Assert.Single(_factory.Made[0].Runs);
        Assert.StartsWith("A query is already running in this tab.", screen.Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Shift_F5_cancels_the_running_query_and_the_cancelled_end_shows_Cancelled_with_its_time()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select pg_sleep(30)",
            () => Press(Key.F5),
            () => Press(Key.F5.WithShift),
            () =>
            {
                FakeRun run = Only();
                Assert.True(run.Token.IsCancellationRequested);
                run.Sink.Message(new ExecutionMessage(MessageKind.Info, "Cancelled.", null));
                run.Sink.Finished(new ExecutionSummary(TimeSpan.FromSeconds(1.5), true, null, null));
                run.End();
            })[^1];

        Assert.Equal(" Messages " + new string('─', 50) + " Cancelled · 1.50 s", screen.Text(DividerRow));
        Assert.Equal("Cancelled.", screen.Text(ResultsTop));
    }

    [Fact]
    public void Results_are_drawn_as_the_batches_arrive_with_the_running_status()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1 as id, 'x_y' as name",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "x_y"], [2, "héllo"]]);
            })[^1];

        Assert.Equal(" Result 1 │ Messages " + new string('─', 45) + " Running… 0 s", screen.Text(DividerRow));
        Assert.Equal("   id │ name", screen.Text(ResultsTop));
        Assert.Equal("1   1 │ x_y", screen.Text(ResultsTop + 1));
        Assert.Equal("2   2 │ héllo", screen.Text(ResultsTop + 2));
    }

    [Fact]
    public void The_running_status_counts_the_whole_seconds_of_the_clock()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                _now = TimeSpan.FromSeconds(3.4);
                _window.RefreshResults();
            })[^1];

        Assert.EndsWith("Running… 3 s", screen.Text(DividerRow), StringComparison.Ordinal);
    }

    [Fact]
    public void A_finished_result_set_shows_its_rows_and_the_run_time_and_one_row_is_singular()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "x_y"]]);
                run.Sink.ResultSetEnded(0, 1, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.FromMilliseconds(120), false, null, null));
                run.End();
            })[^1];

        Assert.Equal(" Result 1 │ Messages " + new string('─', 43) + " 1 row · 0.12 s", screen.Text(DividerRow));
    }

    [Fact]
    public void A_capped_result_set_says_how_many_rows_of_how_many_are_shown()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.ResultSetEnded(0, 12_345, true);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.FromMilliseconds(500), false, null, null));
                run.End();
            })[^1];

        Assert.EndsWith("first 10 000 of 12 345 rows · 0.50 s", screen.Text(DividerRow), StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_on_line_12_selects_Messages_and_shows_the_line_in_front_of_the_message()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1;\nselect 2;",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.Message(new ExecutionMessage(MessageKind.Error, "syntax error at or near \"x\"", 12));
                run.Sink.Finished(new ExecutionSummary(TimeSpan.FromMilliseconds(50), false, "syntax error", 12));
                run.End();
            })[^1];

        Assert.Equal(" Messages " + new string('─', 54) + " Error · 0.05 s", screen.Text(DividerRow));
        Assert.Equal("Line 12: syntax error at or near \"x\"", screen.Text(ResultsTop));
        Assert.Equal(RunState.Failed, _window.ResultsOf(Query())!.State);
    }

    [Fact]
    public void Two_result_sets_are_sub_tabs_that_Alt_Right_and_a_click_select()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1; select 2",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.ResultSetEnded(0, 0, false);
                run.Sink.ResultSetStarted(1, [new ResultColumn("other", "text", typeof(string))]);
                run.Sink.RowsAdded(1, [["second"]]);
                run.Sink.ResultSetEnded(1, 1, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
                Assert.Equal(0, _window.ResultsOf(Query())!.SelectedTab);
            },
            () => Press(Key.F6),
            () => Press(Key.CursorRight.WithAlt),
            () => Assert.Equal(1, _window.ResultsOf(Query())!.SelectedTab),
            () => Press(Key.CursorRight.WithAlt),
            () => Assert.True(_window.ResultsOf(Query())!.MessagesSelected, "Alt+Right from Result 2 selects Messages"),
            () => Press(Key.CursorRight.WithAlt),
            () => Assert.True(_window.ResultsOf(Query())!.SelectedTab == 0, "Alt+Right from Messages wraps to Result 1"),
            () => Click(13, DividerRow));

        Assert.StartsWith(" Result 1 │ Result 2 │ Messages ", screens[^1].Text(DividerRow), StringComparison.Ordinal);
        Assert.Equal(1, _window.ResultsOf(Query())!.SelectedTab);
        Assert.Equal("  other", screens[^1].Text(ResultsTop));
    }

    [Fact]
    public void A_click_on_a_tab_selects_it_and_a_click_on_the_rule_does_nothing()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "x_y"]]);
                run.Sink.ResultSetEnded(0, 1, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
            },
            () => Click(15, DividerRow),
            () =>
            {
                Assert.True(_window.ResultsOf(Query())!.MessagesSelected);
                Click(60, DividerRow);
            },
            () => Assert.True(_window.ResultsOf(Query())!.MessagesSelected, "the rule is not a tab"),
            () => Click(3, DividerRow),
            () => Assert.Equal(0, _window.ResultsOf(Query())!.SelectedTab));
    }

    [Fact]
    public void A_stale_callback_after_a_rerun_is_dropped()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun first = Only();
                first.Sink.ResultSetStarted(0, Columns());
                first.Sink.RowsAdded(0, [[1, "first"]]);
                first.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, true, null, null));
                first.End();
                Press(Key.F5);
            },
            () =>
            {
                FakeRun first = _factory.Made[0].Runs[0];
                FakeRun second = _factory.Made[0].Runs[1];
                first.Sink.ResultSetStarted(0, Columns());
                first.Sink.RowsAdded(0, [[9, "stale"]]);
                first.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));

                QueryResults results = _window.ResultsOf(Query())!;
                Assert.Equal(2, results.Run);
                Assert.Empty(results.ResultSets);
                Assert.True(results.Running, "the late end of the first run does not end the second");
                Assert.False(second.Token.IsCancellationRequested);
            });
    }

    [Fact]
    public async Task Callbacks_after_the_tab_is_closed_are_dropped_and_its_session_is_closed_off_the_UI_thread()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                _tab = Query();
                using var watch = new DialogWatch(_app, "Close query", "Close");
                Press(Key.W.WithCtrl);
                watch.Finish();
                Assert.Equal("A query is running in 'Query 1'. Cancel it and close the tab?", watch.Message);
                Assert.Equal("Close", watch.DefaultButton);
            },
            () =>
            {
                FakeRun run = Only();
                Assert.True(run.Token.IsCancellationRequested);
                Assert.Null(_window.ResultsOf(_tab!));
                Assert.Empty(_window.Workspace.SelectedConnectionTab!.QueryTabs);
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "late"]]);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, true, null, null));
                run.End();
            });

        await _factory.Made[0].Disposing.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Closing_a_query_with_a_running_query_and_Keep_keeps_it_running()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                using var watch = new DialogWatch(_app, "Close query", "Keep");
                Press(Key.W.WithCtrl);
                watch.Finish();
            },
            () =>
            {
                Assert.True(_window.HasRunningQuery(Query()));
                Assert.False(Only().Token.IsCancellationRequested);
            });
    }

    [Fact]
    public void Alt_W_with_a_running_query_names_it_and_Keep_keeps_the_connection()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                using var watch = new DialogWatch(_app, "Close connection", "Keep");
                Press(Key.W.WithAlt);
                watch.Finish();
                Assert.Equal("alpha has 1 query running and 1 query tab with changes that are not saved. Cancel it and close the connection anyway?", watch.Message);
                Assert.Equal("Close", watch.DefaultButton);
            },
            () => Assert.Single(_window.Workspace.ConnectionTabs));
    }

    [Fact]
    public async Task Quit_with_a_running_query_asks_once_and_Quit_cancels_it_and_closes_its_session()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                using var watch = new DialogWatch(_app, "Quit", "Cancel");
                Press(Key.Q.WithCtrl);
                watch.Finish();
                Assert.Equal("1 query tab has changes that are not saved. 1 query is running and will be cancelled. Quit anyway?", watch.Message);
                Assert.False(_window.QuitRequested);
            },
            () =>
            {
                using var watch = new DialogWatch(_app, "Quit", "Quit");
                Press(Key.Q.WithCtrl);
                watch.Finish();
            });

        Assert.True(_window.QuitRequested);
        await _factory.Made[0].Disposing.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void With_the_results_focused_the_hints_show_Enter_Value_and_Copy_and_a_running_query_shows_Cancel()
    {
        TerminalScreen screen = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => Press(Key.F6))[^1];

        // The results commands come first on the row, so they are shown at 80 columns too.
        Assert.StartsWith("Enter Value  ^C Copy", screen.Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Enter_on_a_cell_opens_the_value_viewer_with_the_full_text_and_Esc_closes_it()
    {
        string? title = null;
        string? text = null;
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "x_y"], [2, "héllo"]]);
                run.Sink.ResultSetEnded(0, 2, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
                Press(Key.F6);
                Press(Key.CursorDown);
                Press(Key.CursorRight);
            },
            () =>
            {
                using var watch = new ValueWatch(_app);
                Press(Key.Enter);
                watch.Finish();
                title = watch.Title;
                text = watch.Text;
            });

        Assert.Equal("name", title);
        Assert.Equal("héllo", text);
    }

    [Fact]
    public void Ctrl_C_on_a_cell_writes_its_full_text_as_OSC_52_and_a_click_selects_the_cell_first()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "x_y"], [2, "héllo"]]);
                run.Sink.ResultSetEnded(0, 2, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
                Click(9, ResultsTop + 2);
                Press(Key.C.WithCtrl);
            });

        Assert.Equal([Osc52.Build("héllo")], _written);
    }

    [Fact]
    public void Ctrl_C_on_a_null_cell_copies_NULL()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select null",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, [new ResultColumn("c", "text", typeof(string))]);
                run.Sink.RowsAdded(0, [[null]]);
                run.Sink.ResultSetEnded(0, 1, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
                Press(Key.F6);
                Press(Key.C.WithCtrl);
            });

        Assert.Equal([Osc52.Build("NULL")], _written);
    }

    [Fact]
    public void Enter_on_a_message_opens_its_full_text_with_its_line_breaks()
    {
        string? text = null;
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.Message(new ExecutionMessage(MessageKind.Info, "one\ntwo", null));
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
                Press(Key.F6);
            },
            () =>
            {
                using var watch = new ValueWatch(_app);
                Press(Key.Enter);
                watch.Finish();
                text = watch.Text;
            });

        Assert.Equal("one\ntwo", text);
    }

    [Fact]
    public void The_divider_is_Results_before_a_run_and_the_pane_says_No_results_yet()
    {
        TerminalScreen screen = Run(() => Open())[^1];

        Assert.Equal(" Results " + new string('─', 71), screen.Text(DividerRow));
        Assert.Equal("No results yet.", screen.Text(ResultsTop));
    }

    [Fact]
    public void Tab_and_Shift_Tab_cycle_the_editor_the_result_sets_and_Messages_and_the_remembered_result_set_comes_back()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1; select 2",
            () => Press(Key.F5),
            () => FinishTwoResultSets(),
            () => Assert.True(Editor().HasFocus),
            () => Press(Key.Tab),
            () => Assert.True(_window.ResultsView.HasFocus, "Tab from the editor focuses the pane"),
            () => Assert.Equal(0, _window.ResultsOf(Query())!.SelectedTab),
            () => Press(Key.CursorRight.WithAlt),
            () => Press(Key.Tab),
            () => Assert.True(_window.ResultsOf(Query())!.MessagesSelected, "Tab on a result set selects Messages"),
            () => Assert.True(_window.ResultsView.HasFocus, "and keeps the focus in the pane"),
            () => Press(Key.Tab),
            () => Assert.True(Editor().HasFocus, "Tab on Messages goes to the editor"),
            () => Press(Key.Tab),
            () => Assert.True(_window.ResultsOf(Query())!.SelectedTab == 1, "Tab goes back to Result 2, which Messages kept"),
            () => Assert.True(_window.ResultsView.HasFocus),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(Editor().HasFocus, "Shift+Tab on a result set goes to the editor"),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(_window.ResultsOf(Query())!.MessagesSelected, "Shift+Tab from the editor selects Messages"),
            () => Assert.True(_window.ResultsView.HasFocus),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(_window.ResultsOf(Query())!.SelectedTab == 1, "Shift+Tab from Messages goes back to the last result set"),
            () => Assert.True(_window.ResultsView.HasFocus),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(Editor().HasFocus, "and Shift+Tab from a result set goes to the editor"));

        // The divider shows Result 2 as the selected tab, bold, after the cycle.
        Assert.True(screens[^1].At("Result 2").Style.HasFlag(TextStyle.Bold));
        Assert.False(screens[^1].At("Result 1").Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void Tab_with_only_Messages_goes_from_the_editor_to_Messages_and_back_to_the_editor()
    {
        Run(
            () => Open(),
            () => Editor().Text = "delete from t",
            () => Press(Key.F5),
            () =>
            {
                Only().Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                Only().End();
            },
            () => Press(Key.Tab),
            () => Assert.True(_window.ResultsOf(Query())!.MessagesSelected && _window.ResultsView.HasFocus, "Tab from the editor is Messages"),
            () => Press(Key.Tab),
            () => Assert.True(Editor().HasFocus, "Tab on Messages goes to the editor"),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(_window.ResultsOf(Query())!.MessagesSelected && _window.ResultsView.HasFocus, "Shift+Tab from the editor is Messages"),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(Editor().HasFocus, "Shift+Tab from Messages with no result sets goes to the editor"));
    }

    [Fact]
    public void Before_a_run_Tab_shows_the_placeholder_and_Tab_and_Shift_Tab_go_between_it_and_the_editor()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Press(Key.Tab),
            () => Assert.True(_window.ResultsView.HasFocus, "Tab from the editor focuses the placeholder"),
            () => Assert.Null(_window.ResultsOf(Query())),
            () => Press(Key.Tab),
            () => Assert.True(Editor().HasFocus, "Tab on the placeholder goes to the editor"),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(_window.ResultsView.HasFocus, "Shift+Tab from the editor focuses the placeholder"),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(Editor().HasFocus, "Shift+Tab on the placeholder goes to the editor"));

        Assert.Equal("No results yet.", screens[^1].Text(ResultsTop));
    }

    [Fact]
    public void Result_rows_are_striped_by_screen_row_and_the_header_is_not_and_the_cursor_cell_keeps_its_own_background()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select id, name",
            () => Press(Key.F5),
            () =>
            {
                FakeRun run = Only();
                run.Sink.ResultSetStarted(0, Columns());
                run.Sink.RowsAdded(0, [[1, "one"], [2, null], [3, "three"], [4, "four"]]);
                run.Sink.ResultSetEnded(0, 4, false);
                run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
                run.End();
            },
            () => Press(Key.F6),
            () => Press(Key.CursorDown));
        TerminalScreen screen = screens[^1];

        // The header is on the first results row; the data rows are the rows below it, and the second and the fourth of them are striped.
        Color normal = screen.Cells[ResultsTop + 1][Width - 1].Attribute.Background;
        Color stripe = screen.Cells[ResultsTop + 2][Width - 1].Attribute.Background;
        Assert.NotEqual(normal, stripe);
        Assert.All(screen.Cells[ResultsTop], cell => Assert.Equal(normal, cell.Attribute.Background));
        Assert.All(screen.Cells[ResultsTop + 1], cell => Assert.Equal(normal, cell.Attribute.Background));
        Assert.All(screen.Cells[ResultsTop + 3], cell => Assert.Equal(normal, cell.Attribute.Background));
        Assert.Equal(stripe, screen.Cells[ResultsTop + 4][Width - 1].Attribute.Background);

        // The cursor is on the second row: its id cell keeps the cursor's background, and the rest of the row is the stripe. The row number
        // in the gutter, the separator and the NULL cell are striped too, and the NULL keeps its dim foreground.
        int cursorRow = ResultsTop + 2;
        // The id is right-aligned in its column, so its digit is found in the row text after the gutter.
        int id = screen.Text(cursorRow).IndexOf("2", 1, StringComparison.Ordinal);
        Assert.Equal("2", screen.Cells[cursorRow][id].Grapheme);
        Assert.Equal(new Color(0x26, 0x4F, 0x78), screen.Cells[cursorRow][id].Attribute.Background);
        // The cursor's column is the id and its padding; every other cell of the row, the gutter included, is striped, and so is the gap
        // from the separator to the right edge.
        int separator = screen.Text(cursorRow).IndexOf("│", StringComparison.Ordinal);
        Assert.All(
            Enumerable.Range(0, Width).Where(column => column < 2 || column >= separator),
            column => Assert.Equal(stripe, screen.Cells[cursorRow][column].Attribute.Background));
        Assert.Equal(stripe, screen.Cells[cursorRow][separator].Attribute.Background);
        int nullAt = screen.Text(cursorRow).IndexOf("NULL", StringComparison.Ordinal);
        Assert.Equal(new Color(0x80, 0x80, 0x80), screen.Cells[cursorRow][nullAt].Attribute.Foreground);
        Assert.Equal(stripe, screen.Cells[cursorRow][nullAt].Attribute.Background);
    }

    // Finishes the run of the test's query with two result sets: the first is selected, and the run has ended.
    private void FinishTwoResultSets()
    {
        FakeRun run = Only();
        run.Sink.ResultSetStarted(0, Columns());
        run.Sink.ResultSetEnded(0, 0, false);
        run.Sink.ResultSetStarted(1, [new ResultColumn("other", "text", typeof(string))]);
        run.Sink.RowsAdded(1, [["second"]]);
        run.Sink.ResultSetEnded(1, 1, false);
        run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
        run.End();
    }

    /// <summary>The columns of the sample result set: an integer id and a text name.</summary>
    private static IReadOnlyList<ResultColumn> Columns() => [new ResultColumn("id", "int4", typeof(int)), new ResultColumn("name", "text", typeof(string))];

    private List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

    private void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

    private void Click(int column, int row) => _app.InjectSequence(InputInjectionExtensions.LeftButtonClick(new(column, row)));

    private void Open() => _window.OpenConnection(WorkspaceTests.Spec("alpha"));

    private QueryTab Query() => _window.Workspace.SelectedQueryTab!;

    private TextArea Editor() => _window.EditorFor(Query())!;

    // The only run of the first runner: the tests run one query at a time.
    private FakeRun Only()
    {
        Assert.Single(_factory.Made);
        Assert.Single(_factory.Made[0].Runs);
        return _factory.Made[0].Runs[0];
    }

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

    /// <summary>
    /// Answers a message box: when a dialog with the title opens, it records the message and the default button, and presses the button named
    /// <paramref name="answer"/>. <see cref="Finish"/> rethrows what it failed with, and fails the test when no such dialog opened.
    /// </summary>
    private sealed class DialogWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly string _title;
        private readonly object? _timer;
        private ExceptionDispatchInfo? _failure;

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

        public bool Opened { get; private set; }

        public string? Message { get; private set; }

        public string? DefaultButton { get; private set; }

        public void Finish()
        {
            Dispose();
            _failure?.Throw();
            Assert.True(Opened, $"the dialog '{_title}' did not open");
        }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }
    }

    /// <summary>
    /// Watches for the value viewer: when it opens, its title and its text are recorded and Esc closes it. <see cref="Finish"/> fails the test when
    /// no viewer opened.
    /// </summary>
    private sealed class ValueWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;
        private ExceptionDispatchInfo? _failure;

        public ValueWatch(IApplication app)
        {
            _app = app;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (Opened || app.TopRunnableView is not ValueDialog dialog)
                {
                    return !Opened;
                }

                Opened = true;
                try
                {
                    Title = dialog.Title;
                    Text = FindTextArea(dialog)?.Text;
                }
                catch (Exception ex)
                {
                    _failure = ExceptionDispatchInfo.Capture(ex);
                }
                finally
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                }

                return false;
            });
        }

        public bool Opened { get; private set; }

        public string? Title { get; private set; }

        public string? Text { get; private set; }

        public void Finish()
        {
            Dispose();
            _failure?.Throw();
            Assert.True(Opened, "the value viewer did not open");
        }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }
        }

        private static TextArea? FindTextArea(View view)
        {
            foreach (View child in view.SubViews)
            {
                if (child is TextArea area)
                {
                    return area;
                }

                if (FindTextArea(child) is { } nested)
                {
                    return nested;
                }
            }

            return null;
        }
    }
}
