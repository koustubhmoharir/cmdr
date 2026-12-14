using Csvedit.Core.Formulas;
using System.Text;
using Csvedit.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

/// <summary>
/// The grid window as drawn: the header and the rows with their gutter numbers, the message line with the cursor cell and, at its right, the cursor's
/// row and column, the key hints, and the keys that move the cursor, freeze, select and quit.
/// </summary>
/// <remarks>
/// The window's document is opened with a queue as its <c>invoke</c>: the scan's batches are applied when the test drains the queue, on the
/// application's thread, so the screens are deterministic. A dialog is watched by <see cref="DialogWatch"/>, which fails a test whose dialog does not open.
/// </remarks>
[Collection("Terminal GUI")]
public sealed partial class MainWindowTests : IDisposable
{
    // The window is 60 columns by 10 rows: the headers on rows 0 and 1, the rows below, the message line on row 8 and the hints on row 9.
    private const int Width = 60;
    private const int Height = 10;
    private const int MessageRow = 8;
    private const int HintsRow = 9;

    // A header and three rows: the first column numeric, the second text, the third numeric.
    private const string Small = "id,name,amount\n1,Ann,10.5\n2,Bob,7\n3,Cy,100\n";

    private readonly List<string> _folders = [];

    [Fact]
    public void A_small_file_shows_the_header_the_rows_with_their_gutter_numbers_and_the_row_and_column_at_the_right_of_the_message_line()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(file, Width, Height);
        TerminalScreen screen = session.Screens[0];

        Assert.Equal("row 1 / 3  col 1 / 3", WindowFixture.MessagePosition(screen.Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
        Assert.Equal(Line("   A Integer │ B Text │ C Decimal"), screen.Line(0));
        Assert.Equal(Line("   id        │ name   │ amount"), screen.Line(1));
        var type = screen.At("Integer").Foreground;
        Assert.NotEqual(screen.At("id").Foreground, type);
        Assert.NotEqual(screen.At("A ").Foreground, type);
        Assert.True(Math.Abs(type.R - type.B) < 30);
        Assert.Equal(Line("1          1 │ Ann    │      10.5"), screen.Line(2));
        Assert.Equal(Line("2          2 │ Bob    │         7"), screen.Line(3));
        Assert.Equal(Line("3          3 │ Cy     │       100"), screen.Line(4));
        Assert.Equal(Line(string.Empty), screen.Line(5));
    }

    [Fact]
    public void The_grid_distinguishes_both_Boolean_values_from_each_other_and_from_invalid_values()
    {
        OpenedCsv file = Opened("flags.csv", "label,flag\none,yes\ntwo,TRUE\nthree,false\n");
        Session session = RunQueued(file, Width, Height, null,
            (_, window, _) =>
            {
                window.Model.SetColumnType([1], CsvColumnType.Boolean);
                window.SubViews.OfType<DataGrid>().Single().Redraw();
            });
        TerminalScreen screen = session.Screens[1];
        var yes = screen.At("yes").Foreground;
        var on = screen.At("TRUE").Foreground;
        var off = screen.At("false").Foreground;
        Assert.True(yes.R > yes.G && yes.R > yes.B);
        Assert.True(on.G > on.R && on.G > on.B);
        Assert.NotEqual(on, off);
        Assert.NotEqual(yes, off);
        Assert.NotEqual(screen.At("three").Foreground, off);
    }

    [Fact]
    public void Outliers_in_a_typed_column_are_red_and_Text_restores_the_normal_foreground()
    {
        OpenedCsv file = Opened("data.csv", "id\n1\nbad\n2\n3\n4\n5\n6\n7\n8\n9\n");
        Session session = RunQueued(file, Width, Height, null,
            (_, window, _) =>
            {
                window.Model.SetColumnType([0], CsvColumnType.Text);
                window.SubViews.OfType<DataGrid>().Single().Redraw();
            });
        Assert.Contains("Integer", session.Screens[0].Line(0));
        var red = session.Screens[0].At("bad").Foreground;
        Assert.True(red.R > red.G && red.R > red.B);
        Assert.NotEqual(red, session.Screens[1].At("bad").Foreground);
    }

    [Fact]
    public void The_message_line_shows_the_cursor_cell_as_its_column_name_and_value()
    {
        OpenedCsv file = Opened("data.csv", Small);

        TerminalScreen screen = Run(file, Width, Height).Screens[0];

        Assert.Equal("id: 1", WindowFixture.MessageLeft(screen.Line(MessageRow)));
    }

    [Fact]
    public void The_hints_line_shows_the_grid_keys_with_the_palette_and_quit_at_the_right()
    {
        OpenedCsv file = Opened("data.csv", Small);

        TerminalScreen screen = Run(file, Width, Height).Screens[0];

        // The right-hand commands remain visible when the left group is clipped.
        Assert.Equal(Line("↑↓←→ Move  Alt+F Formulas  Alt+Z Fre…  ^F1 Commands  ^Q Quit"), screen.Line(HintsRow));
    }

    [Fact]
    public void While_the_index_is_reading_the_position_says_reading_and_the_screen_shows_the_rows_read_so_far()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, file.Guess.Layout!, 0, new LayoutMemory(null), queue.Post, (_, _) => () => { });
        host.Window = window;

        // Nothing is drained yet: the scan's batches are queued, so the window has no rows.
        Assert.Contains("… reading", window.PositionText(), StringComparison.Ordinal);
        Assert.False(window.Document.Index.Complete);

        queue.WaitUntil(() => window.Document.Index.Complete);

        Assert.Equal("row 1 / 3  col 1 / 3", window.PositionText());
    }

    [Fact]
    public void Arrow_keys_move_the_cursor_and_the_message_line_and_the_position_follow()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            Width,
            Height,
            (_, window) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.NewKeyDownEvent(Key.CursorRight));

        Assert.Equal("row 2 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
        Assert.Equal("id: 2", WindowFixture.MessageLeft(session.Screens[1].Line(MessageRow)));
        Assert.Equal("row 2 / 3  col 2 / 3", WindowFixture.MessagePosition(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
        Assert.Equal("name: Bob", WindowFixture.MessageLeft(session.Screens[2].Line(MessageRow)));
    }

    [Fact]
    public void Tab_moves_to_the_next_cell_and_wraps_to_the_first_cell_of_the_next_row_and_Shift_Tab_goes_back()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            Width,
            Height,
            (_, window) => window.NewKeyDownEvent(Key.Tab),
            (_, window) => window.NewKeyDownEvent(Key.Tab),
            (_, window) => window.NewKeyDownEvent(Key.Tab),
            (_, window) => window.NewKeyDownEvent(Key.Tab.WithShift));

        // Two cells along the first row, then the wrap to the first cell of the second row.
        Assert.Equal("row 1 / 3  col 3 / 3", WindowFixture.MessagePosition(session.Screens[2].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
        Assert.Equal("row 2 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[3].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
        Assert.Equal("id: 2", WindowFixture.MessageLeft(session.Screens[3].Line(MessageRow)));
        Assert.Equal("row 1 / 3  col 3 / 3", WindowFixture.MessagePosition(session.Screens[4].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Tab_at_the_last_cell_of_the_last_row_does_not_move()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            Width,
            Height,
            (_, window) => window.NewKeyDownEvent(Key.End.WithCtrl),
            (_, window) => window.NewKeyDownEvent(Key.End),
            (_, window) => window.NewKeyDownEvent(Key.Tab));

        Assert.Equal("row 3 / 3  col 3 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(WindowFixture.MessageRow)));
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Alt_Z_freezes_the_columns_through_the_cursor_and_draws_the_frozen_separator()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            Width,
            Height,
            (_, window) => window.NewKeyDownEvent(Key.CursorRight),
            (_, window) => window.NewKeyDownEvent(Key.Z.WithAlt));

        Assert.Equal(2, session.Window.Model.Position.FrozenColumns);
        Assert.Contains("┃", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_Space_selects_the_cursor_column_and_draws_its_header_in_the_cursor_colours()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            Width,
            Height,
            (_, window) => window.NewKeyDownEvent(Key.CursorRight),
            (_, window) => window.NewKeyDownEvent(MainWindow.SelectColumnKey));

        Assert.Equal(new[] { 1 }, session.Window.Model.Selection.SelectedColumns.Order());
        Assert.Equal(CursorRow.Background, session.Screens[^1].At("name").Background);
    }

    [Fact]
    public void Ctrl_Q_closes_the_window()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(file, Width, Height, (_, window) => window.NewKeyDownEvent(Key.Q.WithCtrl));

        Assert.Equal(1, session.Host.QuitCount);
    }

    // A line of the 60-column window: the text at the left edge, padded to the full width.
    private static string Line(string text) => text.PadRight(Width);

    private OpenedCsv Opened(string name, string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"csvedit-window-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path);
        Assert.Null(error);
        return file!;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (string dir in _folders)
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    // Runs the window in a fresh application, shown in a tab. The scan is drained before the first screen, and before each step, on the application's thread.
    private static Session Run(OpenedCsv file, int width, int height, params Action<IApplication, MainWindow>[] steps)
    {
        var queue = new PostQueue();
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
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
                step(app, window);
            })).ToArray());
        return new Session(screens, window, host, editor);
    }

    private sealed record Session(List<TerminalScreen> Screens, MainWindow Window, FakeEditorHost Host, IEditorSession Editor);
}
