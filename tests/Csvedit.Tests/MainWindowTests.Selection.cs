using Csvedit.Tui;
using Shared.Tui.Grid;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The selection, copy, go-to, search, count, value and scroll keys of the window. A search or a count runs in the background and posts its result to
/// the window's queue, so the steps here wait on the queue with <see cref="PostQueue.WaitUntil"/> until the result is applied: no sleeps.
/// </summary>
public sealed partial class MainWindowTests
{
    // Four data rows: the rows 1 and 3 hold "match" in their name column, row 2 does not.
    private const string Matches = "id,name\n1,match\n2,x\n3,match\n";

    // Two data rows whose name column holds a quoted value with quotes in it.
    private const string Quoted = "id,name\n1,\"He said \"\"hi\"\"\"\n2,plain\n";

    [Fact]
    public void Shift_arrows_then_Ctrl_C_copy_the_range_as_tab_separated_text_to_the_application_clipboard()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var clipboard = new FakeClipboard();

        Session session = RunQueued(
            file,
            Width,
            Height,
            clipboard,
            (_, window, _) => window.NewKeyDownEvent(Key.CursorDown.WithShift),
            (_, window, _) => window.NewKeyDownEvent(Key.CursorRight.WithShift),
            (_, window, _) => window.NewKeyDownEvent(Key.C.WithCtrl));

        Assert.Equal("1\tAnn\n2\tBob", clipboard.Text);
        Assert.Equal("Copied 4 cells", WindowFixture.MessageLeft(session.Screens[^1].Text(MessageRow)));
    }

    [Fact]
    public void Ctrl_C_without_a_selection_copies_the_cursor_cell()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var clipboard = new FakeClipboard();

        Session session = RunQueued(
            file,
            Width,
            Height,
            clipboard,
            (_, window, _) => window.NewKeyDownEvent(Key.CursorRight),
            (_, window, _) => window.NewKeyDownEvent(Key.C.WithCtrl));

        Assert.Equal("Ann", clipboard.Text);
        Assert.Equal("Copied 1 cell", WindowFixture.MessageLeft(session.Screens[^1].Text(MessageRow)));
    }

    [Fact]
    public void Ctrl_A_selects_every_cell_and_the_cursor_stays()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunQueued(file, Width, Height, null, (_, window, _) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window, _) => window.NewKeyDownEvent(Key.A.WithCtrl));

        Assert.True(session.Window.Model.Position.AllSelected);
        Assert.Equal((1, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
        Assert.Equal("row 2 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_C_after_Ctrl_A_copies_every_cell_with_the_quotes_of_a_value_doubled_and_the_quoted_ones_quoted()
    {
        OpenedCsv file = Opened("data.csv", Quoted);
        var clipboard = new FakeClipboard();

        RunQueued(
            file,
            Width,
            Height,
            clipboard,
            (_, window, _) => window.NewKeyDownEvent(Key.A.WithCtrl),
            (_, window, _) => window.NewKeyDownEvent(Key.C.WithCtrl));

        Assert.Equal("1\t\"He said \"\"hi\"\"\"\n2\tplain", clipboard.Text);
    }

    [Fact]
    public void Alt_C_copies_the_range_as_csv_in_the_file_delimiter_and_quoting()
    {
        OpenedCsv file = Opened("data.csv", Quoted);
        var clipboard = new FakeClipboard();

        Session session = RunQueued(
            file,
            Width,
            Height,
            clipboard,
            (_, window, _) => window.NewKeyDownEvent(Key.A.WithCtrl),
            (_, window, _) => window.NewKeyDownEvent(MainWindow.CopyCsvKey));

        Assert.Equal("1,\"He said \"\"hi\"\"\"\n2,plain", clipboard.Text);
        Assert.Equal("Copied 4 cells as CSV", WindowFixture.MessageLeft(session.Screens[^1].Text(MessageRow)));
    }

    [Fact]
    public void A_drag_keeps_the_cell_where_it_started_current_and_the_position_shows_it()
    {
        OpenedCsv file = Opened("data.csv", Small);
        static void Raise(IApplication app, MouseFlags flags, int x, int y) =>
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = flags, ScreenPosition = new(x, y) });

        Session session = RunQueued(
            file,
            Width,
            Height,
            null,
            (app, _, _) => Raise(app, MouseFlags.LeftButtonPressed, 5, 4),
            (app, _, _) => Raise(app, MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, 5, 2),
            (app, _, _) => Raise(app, MouseFlags.LeftButtonReleased, 5, 2));

        Assert.Equal((2, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
        Assert.Equal((0, 0), (session.Window.Model.Position.AnchorRow, session.Window.Model.Position.AnchorColumn));
        Assert.Equal("row 3 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
    }

    [Fact]
    public void Tab_drops_the_range()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunQueued(
            file,
            Width,
            Height,
            null,
            (_, window, _) => window.NewKeyDownEvent(Key.CursorDown.WithShift),
            (_, window, _) => window.NewKeyDownEvent(Key.Tab));

        Assert.Null(session.Window.Model.Position.AnchorRow);
    }

    [Fact]
    public void Ctrl_G_with_a_row_goes_to_that_row_and_keeps_the_column()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunQueued(file, Width, Height, null, (app, window, _) => GoTo(app, "3"));

        Assert.Equal((2, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
        Assert.Equal("row 3 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_G_with_a_row_and_a_column_number_goes_to_that_column()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunQueued(file, Width, Height, null, (app, window, _) => GoTo(app, "3:2"));

        Assert.Equal((2, 1), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
    }

    [Fact]
    public void Ctrl_G_with_a_column_name_goes_to_that_column()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunQueued(file, Width, Height, null, (app, window, _) => GoTo(app, "3:name"));

        Assert.Equal((2, 1), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
    }

    [Fact]
    public void Ctrl_G_with_text_that_names_no_row_shows_its_message_and_stays_open_until_Esc()
    {
        OpenedCsv file = Opened("data.csv", Small);
        string? error = null;

        Session session = RunQueued(file, Width, Height, null, (app, window, _) =>
        {
            using var dialog = new DialogWatch(app, "the go-to dialog", view => view is GoToDialog, open =>
            {
                var goTo = (GoToDialog)open;
                goTo.Field.Text = "x";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                error = goTo.Error.Text;
                CloseIfOpen(app, goTo);
            });
            app.Keyboard.RaiseKeyDownEvent(MainWindow.GoToKey);
            dialog.Finish();
        });

        Assert.Equal(CsvGoTo.Hint, error);
        Assert.Equal((0, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
    }

    [Fact]
    public void Ctrl_G_with_Esc_changes_nothing()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = RunQueued(file, Width, Height, null, (app, window, _) => GoTo(app, "3", cancel: true));

        Assert.Equal((0, 0), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
    }

    [Fact]
    public void Ctrl_F_then_the_text_then_Enter_moves_to_the_first_match_and_F3_moves_on_and_wraps_with_a_message()
    {
        OpenedCsv file = Opened("data.csv", Matches);

        Session session = RunQueued(
            file,
            Width,
            Height,
            null,
            (app, _, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey),
            (app, window, queue) =>
            {
                SearchField(window).Text = "match";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                queue.WaitUntil(() => window.Model.Position.Column == 1);
            },
            (app, window, queue) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FindNextKey);
                queue.WaitUntil(() => window.Model.Position.Row == 2);
            },
            (app, window, queue) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FindNextKey);
                queue.WaitUntil(() => window.Model.Position.Row == 0);
            });

        Assert.True(session.Window.Search.IsOpen);
        Assert.Equal((0, 1), (session.Window.Model.Position.Row, session.Window.Model.Position.Column));
        Assert.Equal(GridSearchController.Wrapped, WindowFixture.MessageLeft(session.Screens[^1].Text(MessageRow)));
    }

    [Fact]
    public void Esc_in_the_empty_search_field_closes_the_bar()
    {
        OpenedCsv file = Opened("data.csv", Matches);

        Session session = RunQueued(
            file,
            Width,
            Height,
            null,
            (app, _, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey),
            (app, _, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc));

        Assert.False(session.Window.Search.IsOpen);
        Assert.Equal("row 1 / 3  col 1 / 2", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Alt_N_counts_the_rows_that_match_in_the_background_and_says_how_many()
    {
        OpenedCsv file = Opened("data.csv", Matches);

        RunQueued(
            file,
            Width,
            Height,
            null,
            (app, _, _) => app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey),
            (app, window, queue) =>
            {
                // The bar's field keeps Alt+N for itself, so the count is asked from the grid, where Enter has moved the focus.
                SearchField(window).Text = "match";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                queue.WaitUntil(() => !window.Search.IsSearching);
                window.NewKeyDownEvent(MainWindow.CountKey);
                queue.WaitUntil(() => TerminalHarness.Snapshot(app, window, Width, Height).Text(MessageRow).Contains("2 rows match", StringComparison.Ordinal));
            });
    }

    [Fact]
    public void Alt_N_with_the_focus_in_the_search_bar_counts_the_bars_query_and_says_how_many()
    {
        OpenedCsv file = Opened("data.csv", Matches);

        RunQueued(
            file,
            Width,
            Height,
            null,
            (app, window, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(MainWindow.FindKey);
                Assert.True(window.Search.Bar.HasFieldFocus);
                SearchField(window).Text = "match";
            },
            (app, window, queue) =>
            {
                // The field declines Alt+N and the bar passes it on, so the window counts with the focus still in the bar.
                app.Keyboard.RaiseKeyDownEvent(MainWindow.CountKey);
                queue.WaitUntil(() => TerminalHarness.Snapshot(app, window, Width, Height).Text(MessageRow).Contains("2 rows match", StringComparison.Ordinal));
                Assert.True(window.Search.Bar.HasFieldFocus);
            });
    }

    [Fact]
    public void Ctrl_Enter_shows_the_cursor_cells_whole_value_titled_with_the_column_name()
    {
        OpenedCsv file = Opened("data.csv", Quoted);
        bool shown = false;

        RunQueued(file, Width, Height, null, (app, window, _) =>
        {
            window.NewKeyDownEvent(Key.Tab);
            using var dialog = new DialogWatch(app, "the value viewer", view => view is ValueDialog { Title: "name" }, open =>
            {
                TerminalScreen screen = TerminalHarness.Snapshot(app, open, Width, Height);
                shown = Enumerable.Range(0, Height).Any(row => screen.Text(row).Contains("He said \"hi\"", StringComparison.Ordinal));
                CloseIfOpen(app, open);
            });
            app.Keyboard.RaiseKeyDownEvent(MainWindow.ValueKey);
            dialog.Finish();
        });

        Assert.True(shown);
    }

    [Fact]
    public void Ctrl_Down_scrolls_one_row_keeping_the_cursor_and_Ctrl_Up_scrolls_back()
    {
        OpenedCsv file = Opened("data.csv", Numbered(30));

        Session session = RunQueued(
            file,
            Width,
            Height,
            null,
            (_, window, _) =>
            {
                window.NewKeyDownEvent(Key.CursorDown);
                window.NewKeyDownEvent(Key.CursorDown);
                window.NewKeyDownEvent(Key.CursorDown);
            },
            (_, window, _) => window.NewKeyDownEvent(MainWindow.ScrollDownKey),
            (_, window, _) => window.NewKeyDownEvent(MainWindow.ScrollUpKey));

        // Screens: the first, then one after each step (the three cursor moves, then Ctrl+Down, then Ctrl+Up). The grid's rows start on the screen's
        // line 2. After Ctrl+Down the top row is the second one, so the cursor's row (the fourth) is on line 4 and is still the cursor's; after
        // Ctrl+Up the top row is the first again.
        Assert.Equal(3, session.Window.Model.Position.Row);
        Assert.StartsWith(" 2 ", session.Screens[2].Line(2));
        Assert.StartsWith(" 4 ", session.Screens[2].Line(4));
        Assert.StartsWith(" 1 ", session.Screens[3].Line(2));
    }

    [Fact]
    public void Ctrl_Down_does_not_scroll_when_the_cursor_row_would_leave_the_view()
    {
        OpenedCsv file = Opened("data.csv", Numbered(30));

        Session session = RunQueued(file, Width, Height, null, (_, window, _) => window.NewKeyDownEvent(MainWindow.ScrollDownKey));

        Assert.Equal(0, session.Window.Model.Position.FirstRow);
        Assert.StartsWith(" 1 ", session.Screens[^1].Line(2));
    }

    // Four rows of one column named id, the ids 1 to the number given.
    private static string Numbered(int rows) => "id\n" + string.Concat(Enumerable.Range(1, rows).Select(i => $"{i}\n"));

    // The text field of the search bar: the field that takes the query.
    private static TextField SearchField(MainWindow window) => window.Search.Bar.SubViews.OfType<TextField>().Single();

    // Opens the go-to dialog with Ctrl+G, types the text in its field and presses Enter, or Esc when cancel is true. The dialog is watched, so a
    // dialog that does not open fails the test, and one that stays open is closed.
    private static void GoTo(IApplication app, string text, bool cancel = false)
    {
        using var dialog = new DialogWatch(app, "the go-to dialog", view => view is GoToDialog, open =>
        {
            var goTo = (GoToDialog)open;
            goTo.Field.Text = text;
            app.Keyboard.RaiseKeyDownEvent(cancel ? Key.Esc : Key.Enter);
            CloseIfOpen(app, goTo);
        });
        app.Keyboard.RaiseKeyDownEvent(MainWindow.GoToKey);
        dialog.Finish();
    }

    // Closes a dialog that the steps left open, so that a failing test does not wait on it.
    private static void CloseIfOpen(IApplication app, View dialog)
    {
        if (app.TopRunnableView == dialog && dialog is IRunnable runnable)
        {
            app.RequestStop(runnable);
        }
    }

    // Runs the window in a fresh application, with the clipboard given (when given). The steps get the queue of the window's posts, which they
    // drain while they wait for a result.
    private static Session RunQueued(OpenedCsv file, int width, int height, FakeClipboard? clipboard, params Action<IApplication, MainWindow, PostQueue>[] steps)
    {
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        if (clipboard is not null)
        {
            app.Driver.Clipboard = clipboard;
        }

        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { });
        host.Window = window;
        var editor = new CsvEditorSession(window, file.Path);
        editor.Activate();
        queue.WaitUntil(() => window.Document.Index.Complete);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            height,
            steps.Select(step => (Action)(() =>
            {
                queue.Drain();
                step(app, window, queue);
            })).ToArray());
        return new Session(screens, window, host, editor);
    }

    /// <summary>An in-memory clipboard, so that the tests read the text the window copied.</summary>
    private sealed class FakeClipboard : ClipboardBase
    {
        private string _text = string.Empty;

        /// <summary>The text last set.</summary>
        public string Text => _text;

        public override bool IsSupported => true;

        protected override string GetClipboardDataImpl() => _text;

        protected override void SetClipboardDataImpl(string text) => _text = text;
    }
}
