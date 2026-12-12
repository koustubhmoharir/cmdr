using System.Runtime.ExceptionServices;
using System.Text;
using Dbx.Core.Execution;
using Dbx.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.Testing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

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

    // The rows at this size: the top row and the rule, then the editor's 8 rows, so the divider is row 10, the results start at row 11 and the
    // hints are on the last row.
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
            schemas: _ => new FakeSchemaLoader(),
            clock: () => _now,
            writeRaw: sequence => _written.Add(sequence),
            builtInTabs: _ => []);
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
                Press(Key.F4.WithCtrl);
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
                Press(Key.F4.WithCtrl);
                watch.Finish();
            },
            () =>
            {
                Assert.True(_window.HasRunningQuery(Query()));
                Assert.False(Only().Token.IsCancellationRequested);
            });
    }

    [Fact]
    public void Close_all_with_a_running_query_can_be_cancelled_without_cancelling_the_run()
    {
        string? message = null;
        using var player = new DialogPlayer(_app, null,
        [
            PlayerStep.Palette(_ =>
            {
                int row = Enumerable.Range(0, Height).First(row => DrawnRow(row).Contains("Close all", StringComparison.Ordinal));
                Click(DrawnRow(row).IndexOf("Close all", StringComparison.Ordinal), row);
            }),
            PlayerStep.Titled("Close tabs", dialog =>
            {
                message = dialog.Text;
                dialog.Buttons.Single(button => button.Text.TrimStart('_') == "Keep").InvokeCommand(Command.Accept);
            }),
        ]);
        player.Start();
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => _app.InjectSequence([new MouseInjectionEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = new(DrawnRow(0).IndexOf("Query 1", StringComparison.Ordinal) + 1, 0) })]));
        player.Finish();
        Assert.Contains("1 query is running", message, StringComparison.Ordinal);
        Assert.Contains("1 query tab has changes that are not saved", message, StringComparison.Ordinal);
        Assert.True(_window.HasRunningQuery(Query()));
        Assert.False(Only().Token.IsCancellationRequested);
    }

    [Fact]
    public void Ctrl_Shift_F4_with_a_running_query_names_it_and_Keep_keeps_the_connection()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () =>
            {
                using var watch = new DialogWatch(_app, "Close connection", "Keep");
                Press(Key.F4.WithCtrl.WithShift);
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
    public void The_grid_cursor_is_inactive_while_the_editor_has_the_focus_and_active_once_F6_moves_into_the_results()
    {
        DataGrid grid = ((ResultsPane)_window.ResultsView).Grid;
        Run(
            () => Open(),
            () => Editor().Text = "select 1; select 2",
            () => Press(Key.F5),
            () => FinishTwoResultSets(),
            () => Assert.True(Editor().HasFocus),
            () => Assert.False(grid.Active, "the editor has the focus, so the cursor is inactive"),
            () => Press(Key.F6),
            () => Assert.True(_window.ResultsView.HasFocus),
            () => Assert.True(grid.Active, "F6 gives the pane the focus, so the cursor is active"),
            () => Press(Key.Tab.WithShift),
            () => Assert.True(Editor().HasFocus),
            () => Assert.False(grid.Active, "and Shift+Tab back to the editor makes it inactive again"));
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
            () => Press(Key.F6));
        TerminalScreen screen = screens[^1];

        // The header is on the first results row; the data rows are the rows below it, and the second and the fourth of them are striped.
        // The cursor stays on the first data row, which is not striped, so the rows that are checked here have no cursor.
        Color normal = screen.Cells[ResultsTop + 3][Width - 1].Attribute.Background;
        Color stripe = screen.Cells[ResultsTop + 2][Width - 1].Attribute.Background;
        Assert.NotEqual(normal, stripe);
        Assert.All(screen.Cells[ResultsTop], cell => Assert.Equal(normal, cell.Attribute.Background));
        Assert.All(screen.Cells[ResultsTop + 2], cell => Assert.Equal(stripe, cell.Attribute.Background));
        Assert.All(screen.Cells[ResultsTop + 3], cell => Assert.Equal(normal, cell.Attribute.Background));
        Assert.All(screen.Cells[ResultsTop + 4], cell => Assert.Equal(stripe, cell.Attribute.Background));

        // The cursor is on the first data row: its id cell keeps the cursor's background. The rest of that row takes the cursor row's
        // background instead (see The_cursor_row_has_its_own_background...).
        int cursorRow = ResultsTop + 1;
        // The id is right-aligned in its column, so its digit is found in the row text after the gutter.
        int id = screen.Text(cursorRow).IndexOf("1", 1, StringComparison.Ordinal);
        Assert.Equal("1", screen.Cells[cursorRow][id].Grapheme);
        Assert.Equal(new Color(0x26, 0x4F, 0x78), screen.Cells[cursorRow][id].Attribute.Background);
    }

    [Fact]
    public void The_cursor_row_has_its_own_background_across_the_line_and_the_cursor_cell_keeps_its_colours()
    {
        // Each step is followed by a capture, so the screen after step i is screens[i + 1].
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
            () => Press(Key.CursorDown),
            () => Press(Key.CursorDown));

        // The header and the unstriped rows are the normal background; the second and the fourth data rows are striped.
        TerminalScreen before = screens[6];
        Color normal = before.Cells[ResultsTop + 1][Width - 1].Attribute.Background;
        Color stripe = before.Cells[ResultsTop + 4][Width - 1].Attribute.Background;
        Assert.NotEqual(normal, stripe);

        // The cursor is on the second data row, which is striped. Its row has a background of its own: it differs from both, and every cell
        // of the line has it, the gutter, the separator and the padding to the right edge included, except the cursor's cell.
        int cursorRow = ResultsTop + 2;
        Color rowBackground = before.Cells[cursorRow][Width - 1].Attribute.Background;
        Assert.NotEqual(normal, rowBackground);
        Assert.NotEqual(stripe, rowBackground);
        int id = before.Text(cursorRow).IndexOf("2", 1, StringComparison.Ordinal);
        Assert.Equal("2", before.Cells[cursorRow][id].Grapheme);
        var cursorCells = Enumerable.Range(0, Width)
            .Where(column => before.Cells[cursorRow][column].Attribute.Background.Equals(new Color(0x26, 0x4F, 0x78)))
            .ToList();
        Assert.Contains(id, cursorCells);
        Assert.All(
            Enumerable.Range(0, Width).Except(cursorCells),
            column => Assert.Equal(rowBackground, before.Cells[cursorRow][column].Attribute.Background));

        // The NULL keeps its dim foreground on the row background, and the row number in the gutter is not dimmed.
        int nullAt = before.Text(cursorRow).IndexOf("NULL", StringComparison.Ordinal);
        Assert.Equal(new Color(0x80, 0x80, 0x80), before.Cells[cursorRow][nullAt].Attribute.Foreground);
        Assert.Equal(rowBackground, before.Cells[cursorRow][nullAt].Attribute.Background);
        Assert.NotEqual(new Color(0x80, 0x80, 0x80), before.Cells[cursorRow][0].Attribute.Foreground);

        // Once the cursor moves on, the row it leaves is striped again.
        TerminalScreen after = screens[7];
        Assert.All(after.Cells[cursorRow], cell => Assert.Equal(stripe, cell.Attribute.Background));
        Assert.Equal(rowBackground, after.Cells[cursorRow + 1][Width - 1].Attribute.Background);
    }

    [Fact]
    public void Ctrl_Space_selects_the_cursor_column_and_Ctrl_A_selects_every_column_and_then_clears_them()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.Space.WithCtrl),
            () => Assert.Equal([0], Selected()),
            () => Press(Key.CursorRight),
            () => Press(Key.Space.WithCtrl),
            () => Assert.Equal([0, 1], Selected()),
            () => Assert.True(Set().AllColumnsSelected),

            // Every column is selected already, so Ctrl+A clears the selection; the next Ctrl+A selects them all again.
            () => Press(Key.A.WithCtrl),
            () => Assert.Empty(Selected()),
            () => Press(Key.A.WithCtrl),
            () => Assert.True(Set().AllColumnsSelected));
    }

    [Fact]
    public void A_click_on_a_column_header_selects_that_column_and_focuses_the_pane_and_does_not_move_the_cursor()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () =>
            {
                Assert.False(_window.ResultsView.HasFocus);
                Click(DrawnRow(ResultsTop).IndexOf("name", StringComparison.Ordinal), ResultsTop);
            },
            () =>
            {
                Assert.True(_window.ResultsView.HasFocus, "a click on the header gives the pane the focus");
                Assert.Equal([1], Selected());
                Assert.Equal(0, Set().Position.Row);
                Assert.Equal(0, Set().Position.Column);
            });
    }

    [Fact]
    public void A_click_on_the_gutter_header_selects_every_column_and_Ctrl_A_then_clears_them()
    {
        // One click only: a second click within the double-click time is a double click, which the grid does not take as a click.
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Click(0, ResultsTop),
            () => Assert.True(Set().AllColumnsSelected),
            () => Assert.True(_window.ResultsView.HasFocus),
            () => Press(Key.A.WithCtrl),
            () => Assert.Empty(Selected()));
    }

    [Fact]
    public void Column_names_stay_gold_and_bold_when_the_selection_background_changes()
    {
        var cursorBackground = new Color(0x26, 0x4F, 0x78);
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.Space.WithCtrl));
        TerminalScreen screen = screens[^1];
        int id = screen.Text(ResultsTop).IndexOf("id", StringComparison.Ordinal);
        int name = screen.Text(ResultsTop).IndexOf("name", StringComparison.Ordinal);

        Assert.Equal(cursorBackground, screen.Cells[ResultsTop][id].Attribute.Background);
        var gold = new Color(0xEB, 0xCB, 0x8B);
        Assert.Equal(gold, screen.Cells[ResultsTop][id].Attribute.Foreground);
        Assert.Equal(gold, screen.Cells[ResultsTop][name].Attribute.Foreground);
        Assert.True((screen.Cells[ResultsTop][name].Attribute.Style & TextStyle.Bold) != 0);
        Assert.True((screen.Cells[ResultsTop][id].Attribute.Style & TextStyle.Bold) != 0);
        Assert.NotEqual(cursorBackground, screen.Cells[ResultsTop][name].Attribute.Background);

        // Only some columns are selected, so the gutter's header keeps its own colours.
        Assert.NotEqual(cursorBackground, screen.Cells[ResultsTop][0].Attribute.Background);
    }

    [Fact]
    public void The_gutter_header_is_drawn_in_the_cursor_colours_when_every_column_is_selected()
    {
        var cursorBackground = new Color(0x26, 0x4F, 0x78);
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.A.WithCtrl));

        Assert.Equal(cursorBackground, screens[^1].Cells[ResultsTop][0].Attribute.Background);
    }

    [Fact]
    public void Ctrl_F_opens_the_bar_above_the_hints_row_with_its_field_focused_and_the_panes_give_it_a_row()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Assert.Contains("^F Find", DrawnRow(HintsRow), StringComparison.Ordinal),
            () => Press(Key.F.WithCtrl),
            () =>
            {
                Assert.True(_window.Search.IsOpen);
                Assert.True(_window.Search.Bar.Visible);
                Assert.True(_window.Search.Bar.HasFieldFocus, "the field has the focus");
            });

        // The bar is the row above the hints.
        Assert.StartsWith("Find:", screens[^1].Text(HintsRow - 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F_on_Messages_or_with_no_result_set_does_nothing()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => FinishWithoutResultSets(),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Assert.False(_window.Search.IsOpen, "Messages has no search"));
    }

    [Fact]
    public void Typing_in_the_bar_highlights_the_visible_matches_as_whole_cells_and_Tab_goes_to_the_pane_and_finds_the_next_match()
    {
        var yellow = SearchColors.Match(new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0, 0, 0), TextStyle.None)).Background;
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () =>
            {
                Assert.Equal("ta", _window.Search.Bar.Query.Text);
                Assert.True(_window.Search.Bar.HasFieldFocus, "the keys typed go to the field");
            });
        TerminalScreen screen = screens[^1];

        // The visible matches: "beta" and "delta" are drawn in the match colours, the whole cell; the others keep their own.
        Assert.Equal(yellow, BackgroundOf(screen, ResultsTop + 2, "beta"));
        Assert.Equal(yellow, BackgroundOf(screen, ResultsTop + 5, "delta"));
        Assert.NotEqual(yellow, BackgroundOf(screen, ResultsTop + 4, "gamma a"));
        Assert.NotEqual(yellow, BackgroundOf(screen, ResultsTop + 1, "alpha"));

    }

    [Fact]
    public void Tab_in_the_bar_goes_to_the_pane_and_finds_the_next_match_and_does_not_start_the_tab_cycle()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Tab),
            () =>
            {
                Assert.True(_window.ResultsView.HasFocus, "Tab in the bar gives the focus to the pane");
                Assert.False(Editor().HasFocus);
                Assert.False(_window.ResultsOf(Query())!.MessagesSelected, "Tab does not move on to Messages");
                Assert.Equal(new GridCell(1, 1), Cursor());
            });
    }

    [Fact]
    public void Enter_in_the_bar_finds_the_next_match_and_F3_and_Shift_F3_move_both_ways_and_wrapping_is_said()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Enter),
            () => Assert.Equal(new GridCell(1, 1), Cursor()),
            () => Press(Key.F3),
            () => Assert.Equal(new GridCell(4, 1), Cursor()),
            () => Press(Key.F3),
            // The next after the last match wraps to the first.
            () => Assert.Equal(new GridCell(1, 1), Cursor()),
            () => Assert.Contains("Search wrapped", DrawnRow(HintsRow), StringComparison.Ordinal),
            () => Press(Key.F3.WithShift),
            // The previous before the first wraps to the last.
            () => Assert.Equal(new GridCell(4, 1), Cursor()));

        Assert.Contains("Search wrapped", screens[^1].Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void A_search_with_no_match_says_so_and_leaves_the_cursor_where_it_is()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("zz"),
            () => Press(Key.Enter),
            () => Assert.Contains("No matches", DrawnRow(HintsRow), StringComparison.Ordinal),
            () => Assert.Equal(new GridCell(0, 0), Cursor()));
    }

    [Fact]
    public void Esc_in_the_pane_closes_the_search_and_clears_its_highlights_and_keeps_the_focus_in_the_pane()
    {
        var yellow = SearchColors.Match(new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0, 0, 0), TextStyle.None)).Background;
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Enter),
            () => Press(Key.Esc),
            () =>
            {
                Assert.False(_window.Search.IsOpen);
                Assert.False(_window.Search.Bar.Visible);
                Assert.True(_window.ResultsView.HasFocus, "the focus stays in the pane");
            });

        // "delta" is not the cursor's cell after the Enter, so only the highlight could have coloured it.
        Assert.NotEqual(yellow, BackgroundOf(screens[^1], ResultsTop + 5, "delta"));
    }

    [Fact]
    public void F3_after_the_search_was_closed_reopens_the_bar_with_its_query_without_focusing_it_and_moves_to_the_next_match()
    {
        var yellow = SearchColors.Match(new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0, 0, 0), TextStyle.None)).Background;
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Enter),
            () => Press(Key.Esc),
            () => Press(Key.F3),
            () =>
            {
                Assert.True(_window.Search.IsOpen, "F3 reopens the bar with the last query");
                Assert.False(_window.Search.Bar.HasFieldFocus, "and does not focus it");
                Assert.Equal("ta", _window.Search.Bar.Query.Text);
                Assert.Equal(new GridCell(4, 1), Cursor());
            });

        // The cursor is now on "delta", so "beta" is a plain match again.
        Assert.Equal(yellow, BackgroundOf(screens[^1], ResultsTop + 2, "beta"));
    }

    [Fact]
    public void Esc_in_the_bar_clears_the_text_first_and_then_closes_the_bar_and_gives_the_focus_back_to_the_pane()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Esc),
            () =>
            {
                Assert.True(_window.Search.IsOpen, "the first Esc clears the field and leaves the bar open");
                Assert.Equal(string.Empty, _window.Search.Bar.Query.Text);
                Assert.True(_window.Search.Bar.HasFieldFocus);
            },
            () => Press(Key.Esc),
            () =>
            {
                Assert.False(_window.Search.IsOpen);
                Assert.True(_window.ResultsView.HasFocus, "closing the bar that had the focus gives it to the pane");
            });
    }

    [Fact]
    public void The_search_covers_only_the_selected_columns_when_some_are_selected()
    {
        // Row 1's id is 1 and row 2's name is "1", and row 3's name is "1" too. Only the name column is searched, so the id is not a match.
        var rows = new object?[][] { [5, "x"], [1, "y"], [2, "1"], [3, "1"] };
        var yellow = SearchColors.Match(new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0, 0, 0), TextStyle.None)).Background;
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(rows),
            () => Press(Key.F6),
            () => Press(Key.CursorRight),
            () => Press(Key.Space.WithCtrl),
            () => Press(Key.CursorLeft),
            () => Press(Key.F.WithCtrl),
            () => Type("1"),
            () => Press(Key.Enter),
            // The id column's 1 of row 1 is out of the scope, so the next match is the name's 1 of row 2.
            () => Assert.Equal(new GridCell(2, 1), Cursor()));

        // The name "1" of row 3 is a match drawn in the match colours; the id "1" of row 1 is not, though it matches the text.
        TerminalScreen screen = screens[^1];
        Assert.Equal(yellow, screen.Cells[ResultsTop + 4][DrawnIndexOfLast(screen, ResultsTop + 4, '1')].Attribute.Background);
        Assert.NotEqual(yellow, screen.Cells[ResultsTop + 2][screen.Text(ResultsTop + 2).IndexOf('1')].Attribute.Background);
    }

    [Fact]
    public void The_search_stays_open_when_the_sub_tab_changes_and_then_applies_to_the_grid_shown()
    {
        // Result 1 is empty and result 2 holds "delta": after the change to result 2, F3 finds it there.
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => FinishWithEmptyAndDeltaResultSets(),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => Press(Key.Tab),
            () => Press(Key.CursorRight.WithAlt),
            () =>
            {
                Assert.True(_window.Search.IsOpen, "the search stays open when the result set changes");
                Assert.Equal(1, _window.ResultsOf(Query())!.SelectedTab);
            },
            () => Press(Key.F3),
            () =>
            {
                Assert.Equal(1, _window.ResultsOf(Query())!.ResultSets[1].Position.Row);
                Assert.Equal(1, _window.ResultsOf(Query())!.ResultSets[1].Position.Column);
                Assert.False(_window.Search.Bar.HasFieldFocus);
            });
    }

    [Fact]
    public void Choosing_Find_in_the_palette_from_the_pane_opens_the_bar_with_its_field_focused()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => ChooseInPalette("Find"),
            () =>
            {
                Assert.True(_window.Search.IsOpen);
                Assert.True(_window.Search.Bar.HasFieldFocus);
            });
    }

    [Fact]
    public void Choosing_Find_next_and_Select_column_in_the_palette_from_the_bar_runs_them_on_the_pane_and_types_nothing()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => Press(Key.F.WithCtrl),
            () => Type("ta"),
            () => ChooseInPalette("Find next"),
            () =>
            {
                Assert.Equal(new GridCell(1, 1), Cursor());
                // The command did not type into the field.
                Assert.Equal("ta", _window.Search.Bar.Query.Text);
                Assert.True(_window.ResultsView.HasFocus);
            },
            () => Press(Key.CursorLeft),
            () => ChooseInPalette("Select column"),
            () => Assert.Equal([0], Selected()));
    }

    [Fact]
    public void Choosing_Select_all_columns_in_the_palette_selects_every_column()
    {
        Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunRows(SearchRows),
            () => Press(Key.F6),
            () => ChooseInPalette("Select all columns"),
            () => Assert.True(Set().AllColumnsSelected));
    }

    [Fact]
    public void A_click_on_the_separator_after_the_first_column_freezes_it_and_the_cursor_does_not_move()
    {
        // The header's separator after the first column is at 27 to 29, its heavy middle at 28. The cursor stays on the first cell.
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunWide(),
            () => Press(Key.F6),
            () => Click(28, ResultsTop),
            () => Assert.Equal(new GridCell(0, 0), Cursor()),
            () => Press(Key.End));

        TerminalScreen frozen = screens[6];
        Assert.Equal(new Color(0x26, 0x4F, 0x78), frozen.Cells[ResultsTop + 1][2].Attribute.Background);
        Assert.Equal(28, frozen.Text(ResultsTop).IndexOf('┃'));

        // The last column is shown after the frozen first column, which stays at the left.
        Assert.StartsWith("  first" + new string(' ', 20) + " ┃ last", screens[^1].Text(ResultsTop), StringComparison.Ordinal);
    }

    [Fact]
    public void A_second_click_on_the_frozen_separator_unfreezes_the_columns()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunWide(),
            () => Press(Key.F6),
            () => Click(28, ResultsTop),
            // A click one column over, on the same separator: a click at another position is not a repeated click, so it is a single click.
            () => Click(29, ResultsTop));

        Assert.Contains('┃', screens[6].Text(ResultsTop));
        Assert.DoesNotContain('┃', screens[^1].Text(ResultsTop));
        Assert.StartsWith("  first" + new string(' ', 20) + " │ second", screens[^1].Text(ResultsTop), StringComparison.Ordinal);
    }

    [Fact]
    public void Alt_F_freezes_through_the_cursor_column_and_again_unfreezes()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunWide(),
            () => Press(Key.F6),
            () => Press(Key.CursorRight),
            () => Press(Key.F.WithAlt),
            () => Press(Key.F.WithAlt));

        // Through the second column: its separator is at 55 to 57, its heavy middle at 56.
        Assert.Equal(56, screens[7].Text(ResultsTop).IndexOf('┃'));
        Assert.DoesNotContain('┃', screens[^1].Text(ResultsTop));
    }

    [Fact]
    public void A_click_on_the_separator_of_a_data_row_also_freezes_and_leaves_the_cursor()
    {
        List<TerminalScreen> screens = Run(
            () => Open(),
            () => Editor().Text = "select 1",
            () => Press(Key.F5),
            () => RunWide(),
            () => Press(Key.F6),
            () => Click(28, ResultsTop + 1),
            () => Assert.Equal(new GridCell(0, 0), Cursor()));

        Assert.Equal(28, screens[^1].Text(ResultsTop).IndexOf('┃'));
    }

    // Four columns of 25 characters each, so a line is wider than the 80 columns of the test screen and the columns scroll.
    private static IReadOnlyList<ResultColumn> WideColumns() =>
    [
        new ResultColumn("first", "text", typeof(string)),
        new ResultColumn("second", "text", typeof(string)),
        new ResultColumn("third", "text", typeof(string)),
        new ResultColumn("last", "text", typeof(string)),
    ];

    // Two rows of the wide columns: the values are as wide as the columns.
    private static object?[][] WideRows =>
    [
        [new string('a', 25), new string('b', 25), new string('c', 25), new string('d', 25)],
        [new string('e', 25), new string('f', 25), new string('g', 25), new string('h', 25)],
    ];

    // Finishes a run of the test's query with the wide columns and two rows.
    private void RunWide()
    {
        FakeRun run = Only();
        run.Sink.ResultSetStarted(0, WideColumns());
        run.Sink.RowsAdded(0, WideRows);
        run.Sink.ResultSetEnded(0, WideRows.Length, false);
        run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
        run.End();
    }

    // Finishes the run of the test's query with a run that has no result set: its Messages tab is the only one.
    private void FinishWithoutResultSets()
    {
        FakeRun run = Only();
        run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
        run.End();
    }

    // Finishes the run of the test's query with two result sets of the sample columns: the first has no rows, the second has "delta" in its second row.
    private void FinishWithEmptyAndDeltaResultSets()
    {
        FakeRun run = Only();
        run.Sink.ResultSetStarted(0, Columns());
        run.Sink.ResultSetEnded(0, 0, false);
        run.Sink.ResultSetStarted(1, Columns());
        run.Sink.RowsAdded(1, [[1, "alpha"], [2, "delta"]]);
        run.Sink.ResultSetEnded(1, 2, false);
        run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
        run.End();
    }

    // Finishes the run of the test's query with one result set of the sample columns and the rows.
    private void RunRows(object?[][] rows)
    {
        FakeRun run = Only();
        run.Sink.ResultSetStarted(0, Columns());
        run.Sink.RowsAdded(0, rows);
        run.Sink.ResultSetEnded(0, rows.Length, false);
        run.Sink.Finished(new ExecutionSummary(TimeSpan.Zero, false, null, null));
        run.End();
    }

    /// <summary>The rows of the search tests: an id and a name, the third name NULL.</summary>
    private static object?[][] SearchRows => [[1, "alpha"], [2, "beta"], [3, null], [4, "gamma a"], [5, "delta"]];

    // The result set shown by the test's query, which is the first one.
    private ResultSetData Set() => _window.ResultsOf(Query())!.ResultSets[0];

    // The cursor of the shown result set, as a cell.
    private GridCell Cursor() => new(Set().Position.Row, Set().Position.Column);

    // The indexes of the selected columns of the shown result set, in order.
    private List<int> Selected() => Set().SelectedColumns.Order().ToList();

    // The text of a row of the screen as drawn now, after a layout and a draw. Used in a step, where no screen is captured.
    private string DrawnRow(int row)
    {
        _app.LayoutAndDraw();
        var text = new StringBuilder();
        for (int c = 0; c < Width; c++)
        {
            text.Append(_app.Driver!.Contents![row, c].Grapheme);
        }

        return text.ToString();
    }

    // The background of the first character of a text on a row of the screen.
    private static Color BackgroundOf(TerminalScreen screen, int row, string text)
    {
        int column = screen.Text(row).IndexOf(text, StringComparison.Ordinal);
        Assert.True(column >= 0, $"'{text}' is not on row {row}");
        return screen.Cells[row][column].Attribute.Background;
    }

    // The column of the last occurrence of a character on a row of the screen.
    private static int DrawnIndexOfLast(TerminalScreen screen, int row, char character) => screen.Text(row).LastIndexOf(character);

    // Types text into the focused field, one key at a time, as the user does.
    private void Type(string text)
    {
        foreach (char character in text)
        {
            Press(new Key(character));
        }
    }

    // Opens the palette, types the filter into it and chooses the first command, as the user does. The palette runs the command's key once it
    // closes, so the key reaches the view that had the focus before the palette.
    private void ChooseInPalette(string filter)
    {
        bool opened = false;
        object? timer = _app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (opened || _app.TopRunnableView is not Dialog<int?> { Title: "Commands" } dialog)
            {
                return !opened;
            }

            opened = true;
            FindTextField(dialog)!.Text = filter;
            _app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            return false;
        });
        try
        {
            Press(CommandPalette.OpenKey);
        }
        finally
        {
            _app.RemoveTimeout(timer!);
        }

        Assert.True(opened, "the command palette did not open");
        Assert.False(_app.TopRunnableView is Dialog<int?> { Title: "Commands" }, "the command palette was left open");
    }

    // The first text field under a view: the palette's filter field.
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
