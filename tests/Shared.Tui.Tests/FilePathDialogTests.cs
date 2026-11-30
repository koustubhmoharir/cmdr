using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests;

/// <summary>
/// The File path dialog: its layout (every row on screen, the hint row under them, the sizes from the screen), the middle cut of a path that does not
/// fit, and its keys and clicks (Up, Down, Enter, Esc, a click on a row). The dialog runs under a watch that answers it while it is open.
/// </summary>
[Collection("Terminal GUI")]
public sealed class FilePathDialogTests
{
    private const string Title = "File path";
    private const string Hint = "Enter copy · Esc close";

    private static readonly FilePathEntry Relative = new("Relative to repository cmdr", "docs/readme.md");
    private static readonly FilePathEntry Absolute = new("Absolute", "/home/me/cmdr/docs/readme.md");
    private static readonly FilePathEntry Name = new("Name", "readme.md");

    [Fact]
    public void A_short_path_is_not_cut()
    {
        Assert.Equal("abc", FilePathDialogLayout.CutMiddle("abc", 5));
        Assert.Equal("abcde", FilePathDialogLayout.CutMiddle("abcde", 5));
    }

    [Theory]
    [InlineData("abcdefghij", 5, "ab…ij")]
    [InlineData("abcdefghij", 4, "ab…j")]
    [InlineData("abcdefghij", 2, "a…")]
    [InlineData("abcdefghij", 1, "…")]
    [InlineData("abcdefghij", 0, "")]
    [InlineData("日本語テキスト", 7, "日…ト")]
    public void A_long_path_is_cut_in_the_middle_with_both_ends_kept(string text, int columns, string expected)
    {
        Assert.Equal(expected, FilePathDialogLayout.CutMiddle(text, columns));
    }

    [Fact]
    public void A_cut_never_splits_a_grapheme_cluster()
    {
        // "e" followed by a combining acute accent is one grapheme of one column: the cut keeps it whole or drops it whole.
        string text = "ab" + "é" + "cdefg";

        Assert.Equal("ab…g", FilePathDialogLayout.CutMiddle(text, 4));
    }

    [Fact]
    public void The_layout_fits_the_widest_row_and_the_hint_row_under_it()
    {
        var entries = new[] { new FilePathEntry("Absolute", "/a"), new FilePathEntry("Name", "a") };

        FilePathDialogLayout layout = FilePathDialogLayout.Compute(entries, 80, 24);

        // The row is 8 (label) + 2 + 2 (path) = 12 columns; the hint is 22 columns, the widest. Chrome adds 3 columns. Height: two rows, the hint
        // row and the chrome of 3.
        Assert.Equal(new FilePathDialogLayout(25, 6, false, 8), layout);
    }

    [Fact]
    public void The_layout_is_no_wider_than_the_screen_less_its_margin()
    {
        var entries = new[] { new FilePathEntry("Absolute", new string('x', 200)) };

        FilePathDialogLayout layout = FilePathDialogLayout.Compute(entries, 40, 24);

        Assert.Equal(36, layout.DialogWidth);
        Assert.False(layout.HasScrollBar);
    }

    [Fact]
    public void Rows_taller_than_the_screen_scroll_and_the_dialog_is_one_column_wider_for_the_bar()
    {
        var entries = Enumerable.Range(0, 40).Select(i => new FilePathEntry("Name", $"f{i}")).ToArray();

        FilePathDialogLayout layout = FilePathDialogLayout.Compute(entries, 80, 24);

        // The rows fill the screen less its two margin rows (22). The width is the hint's 22 columns plus the chrome (3) and the scroll bar (1).
        Assert.True(layout.HasScrollBar);
        Assert.Equal(22, layout.DialogHeight);
        Assert.Equal(26, layout.DialogWidth);
    }

    [Fact]
    public void Every_row_and_the_hint_are_on_screen_at_80_by_24()
    {
        TerminalScreen? shown = null;
        Show(80, 24, new[] { Relative, Absolute, Name }, (app, dialog) =>
        {
            shown = Snapshot(app, dialog, 80, 24);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.NotNull(shown);
        Assert.Contains(Title, shown.Text(shown.RowOf(Title)));
        int first = shown.RowOf(Relative.Label);
        Assert.Equal(first + 1, shown.RowOf(Absolute.Label));
        Assert.Equal(first + 2, shown.RowOf(Name.Label));
        Assert.Equal(first + 3, shown.RowOf(Hint));
    }

    [Fact]
    public void Every_row_is_on_screen_at_40_by_12_with_the_path_cut_in_the_middle()
    {
        string deep = "/home/someone/work/projects/very/deep/folder/structure/readme.md";
        TerminalScreen? shown = null;
        Show(40, 12, new[] { new FilePathEntry("Absolute", deep), Name }, (app, dialog) =>
        {
            shown = Snapshot(app, dialog, 40, 12);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.NotNull(shown);
        string row = shown.Text(shown.RowOf("Absolute"));
        Assert.Contains("…", row);
        Assert.Contains("/home/some", row);
        Assert.Contains("readme.md", row);
        Assert.Contains(Hint, shown.Text(shown.RowOf(Hint)));
        Assert.Contains("Name", shown.Text(shown.RowOf("Name")));
    }

    [Fact]
    public void Down_moves_the_selection_and_Enter_returns_that_row()
    {
        string? result = Show(80, 24, new[] { Relative, Absolute, Name }, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });

        Assert.Equal("/home/me/cmdr/docs/readme.md", result);
    }

    [Fact]
    public void Up_at_the_first_row_stays_on_it_and_Enter_returns_it()
    {
        string? result = Show(80, 24, new[] { Relative, Absolute, Name }, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });

        Assert.Equal("docs/readme.md", result);
    }

    [Fact]
    public void Esc_returns_null()
    {
        string? result = Show(80, 24, new[] { Relative, Absolute, Name }, (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc));

        Assert.Null(result);
    }

    [Fact]
    public void A_click_on_a_row_returns_that_rows_text()
    {
        string? result = Show(80, 24, new[] { Relative, Absolute, Name }, (app, dialog) =>
        {
            // The dialog is centred, so the click is on the label's column of the row (the text's columns are the cells' indices).
            TerminalScreen screen = Snapshot(app, dialog, 80, 24);
            int row = screen.RowOf(Name.Label);
            int column = screen.Text(row).IndexOf(Name.Label, StringComparison.Ordinal) + 1;
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(column, row) });
        });

        Assert.Equal("readme.md", result);
    }

    [Fact]
    public void A_list_taller_than_the_screen_scrolls_to_the_last_row_with_End()
    {
        var entries = Enumerable.Range(0, 40).Select(i => new FilePathEntry("Name", $"file{i:00}.txt")).ToArray();
        TerminalScreen? shown = null;
        string? result = Show(40, 12, entries, (app, dialog) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.End);
            shown = Snapshot(app, dialog, 40, 12);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });

        Assert.NotNull(shown);
        Assert.Contains("file39.txt", shown.Text(shown.RowOf(Hint) - 1));
        Assert.Equal("file39.txt", result);
    }

    // Shows the dialog on a screen of the given size. The steps run once it is open, and the dialog's result is returned.
    private static string? Show(int width, int height, IReadOnlyList<FilePathEntry> entries, Action<IApplication, FilePathDialog> whileOpen)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        bool opened = false;
        bool stoppedByTimeout = false;
        Exception? failure = null;
        var waited = System.Diagnostics.Stopwatch.StartNew();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (opened)
            {
                // The steps never close the dialog: it is closed here after a while, so that the test fails rather than waits.
                if (!stoppedByTimeout && waited.Elapsed > TimeSpan.FromSeconds(5) && app.TopRunnableView is FilePathDialog open)
                {
                    stoppedByTimeout = true;
                    app.RequestStop(open);
                }

                return !stoppedByTimeout;
            }

            if (app.TopRunnableView is not FilePathDialog dialog)
            {
                return true;
            }

            opened = true;
            waited.Restart();
            try
            {
                whileOpen(app, dialog);
            }
            catch (Exception ex)
            {
                failure = ex;
                app.RequestStop(dialog);
            }

            return true;
        });

        string? result = FilePathDialog.Ask(app, entries);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        Assert.True(opened, "the dialog did not open");
        Assert.False(stoppedByTimeout, "the steps did not close the dialog");
        return result;
    }

    // Lays out and draws the view, then reads the cells of the screen, as the other dialog tests do.
    private static TerminalScreen Snapshot(IApplication app, View captured, int width, int height)
    {
        app.LayoutAndDraw();
        var driver = app.Driver!;
        var cells = new List<(string Grapheme, Attribute Attribute)[]>(height);
        for (int r = 0; r < height; r++)
        {
            var row = new (string, Attribute)[width];
            for (int c = 0; c < width; c++)
            {
                row[c] = (driver.Contents![r, c].Grapheme, driver.Contents[r, c].Attribute ?? default);
            }

            cells.Add(row);
        }

        return new TerminalScreen(cells, captured.GetAttributeForRole(VisualRole.Focus), captured.GetAttributeForRole(VisualRole.Normal));
    }
}
