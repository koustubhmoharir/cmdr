using Mdedit.Core.Render;
using Mdedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Editor;
using Terminal.Gui.Input;
using Point = System.Drawing.Point;

namespace Mdedit.Tests;

/// <summary>
/// The line-number gutter of view mode and the editor's line numbers in edit mode: the number of each row, the gutter's width, Alt+L in both
/// modes, the choice carried across Alt+E and across the windows of one run, and the view's coordinates after the gutter.
/// </summary>
public sealed partial class MainWindowTests
{
    // A document of 16 lines (the last is the empty line after the final newline) with each block kind: a heading, a paragraph of two source
    // lines that the view joins, a paragraph that wraps at 40 columns, a fenced code block, and a table. At 40 columns the view is 37 wide.
    private const string Blocks = "# Guide\n\nFirst line of the text\nsecond line of the text\n\nA long paragraph that is written on one source line and wraps at forty columns, so its display takes several rows of the view.\n\n```\nlet x = 1;\nlet y = 2;\n```\n\n| a | b |\n| - | - |\n| 1 | 2 |\n";

    // The gutter's first columns of the rows from first to last: the gutter of a document of 16 lines is three columns wide.
    private static string[] GutterRows(TerminalScreen screen, int width, int first, int last) =>
        Enumerable.Range(first, last - first + 1).Select(row => screen.Line(row).Substring(0, width)).ToArray();

    [Fact]
    public void The_view_numbers_each_row_by_the_source_line_it_starts_and_leaves_the_other_rows_blank()
    {
        OpenedFile file = Opened("guide.md", Blocks);

        TerminalScreen screen = RunNumbered(file, 40, 30, new DisplayOptions()).Screens[^1];

        // The heading is line 1. The soft-break paragraph's second source line starts mid-row, so its row (the wrap of the joined text) shows 4.
        // The wrapped paragraph's continuation rows are blank. The fence header is the opening fence, line 8; the code lines are 9 and 10, and
        // the closing fence has no row. The table's borders have no source text, so they are blank; its header is line 13, its data row 15.
        Assert.Equal(
            new[] { " 1 ", "   ", " 3 ", " 4 ", "   ", " 6 ", "   ", "   ", "   ", "   ", " 8 ", " 9 ", "10 ", "   ", "   ", "13 ", "   ", "15 ", "   " },
            GutterRows(screen, 3, 0, 18));
        // The body rows keep the view's own two-column fold gutter, so their text starts at column 3 + 2.
        Assert.Equal(" 1 ▾ Guide", screen.Text(0));
        Assert.Equal("  First line of the text second line", screen.Line(2).Substring(3).TrimEnd());
        Assert.Equal("of the text", screen.Line(3).Substring(5, 11));
    }

    [Fact]
    public void A_nine_line_document_has_a_two_column_gutter_and_the_content_starts_after_it()
    {
        // The nine lines have one digit: the gutter is the digit and a space, so the content starts at column 2.
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = RunNumbered(file, 40, 12, new DisplayOptions()).Screens[0];

        Assert.Equal("1 ▾ Install", screen.Text(0));
        Assert.Equal("3   Intro text.", screen.Text(2));
    }

    [Fact]
    public void A_folded_heading_shows_its_own_line_and_the_next_visible_heading_shows_its_own()
    {
        OpenedFile file = Opened("long.md", Long);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            20,
            new DisplayOptions(),
            (_, window) => window.View.PlaceCaret(Long.IndexOf("## Linux", StringComparison.Ordinal), null),
            (_, window) => window.View.NewKeyDownEvent(RenderedView.ToggleFoldKey)).Screens;

        TerminalScreen folded = screens[^1];
        // Linux is line 5 and stays numbered 5 when folded; the section's lines are hidden, so the next visible heading is Windows, line 10.
        Assert.StartsWith(" 5 ", folded.Line(folded.RowOf("Linux")), StringComparison.Ordinal);
        Assert.StartsWith("10 ", folded.Line(folded.RowOf("Windows")), StringComparison.Ordinal);
        Assert.StartsWith(" 5 ", screens[0].Line(screens[0].RowOf("Linux")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_mark_in_the_number_gutter_follows_the_cursor_and_is_the_only_one()
    {
        OpenedFile file = Opened("guide.md", Blocks);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            30,
            new DisplayOptions(),
            (_, window) => window.View.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.View.NewKeyDownEvent(Key.CursorDown)).Screens;

        // The heading, then both rows of the joined paragraph. The mark is the background of the number's two columns, and the
        // fold gutter has none.
        int[] rows = [0, 2, 3];
        for (int i = 0; i < rows.Length; i++)
        {
            Assert.Equal([(rows[i], 0), (rows[i], 1)], Enumerable.Range(0, 30).SelectMany(row => Enumerable.Range(0, 40).Select(column => (row, column)))
                .Where(cell => screens[i].Cells[cell.row][cell.column].Attribute.Background == Shared.Tui.CurrentLineMark.Number.Background));
            Assert.DoesNotContain(Enumerable.Range(0, 30), row => screens[i].Line(row).Contains('▌', StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Alt_L_in_view_mode_hides_the_gutter_and_shows_it_again()
    {
        OpenedFile file = Opened("guide.md", Blocks);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            30,
            new DisplayOptions(),
            (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey),
            (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey)).Screens;

        Assert.Equal(" 1 ▾ Guide", screens[0].Text(0));
        // With the gutter hidden the view starts at column 0, so the heading and the paragraph are at the left edge.
        Assert.Equal("▾▌Guide", screens[1].Text(0));
        Assert.Equal("  First line of the text second line of", screens[1].Text(2));
        Assert.Equal(" 1 ▾ Guide", screens[2].Text(0));
    }

    [Fact]
    public void Alt_L_in_edit_mode_toggles_the_editor_line_numbers()
    {
        OpenedFile file = Opened("guide.md", Blocks);
        var flags = new List<GutterOptions>();
        var editorHandled = new List<bool>();

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            30,
            new DisplayOptions(),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => flags.Add(window.Editor.GutterOptions),
            // The editor has the focus in edit mode and gets the key first: it declines Alt+L, so the window takes it.
            (_, window) => editorHandled.Add(window.Editor.NewKeyDownEvent(MainWindow.LineNumbersKey)),
            (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey),
            (_, window) => flags.Add(window.Editor.GutterOptions),
            (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey),
            (_, window) => flags.Add(window.Editor.GutterOptions)).Screens;

        Assert.Equal([false], editorHandled);
        Assert.Equal([GutterOptions.LineNumbers | GutterOptions.Folding, GutterOptions.Folding, GutterOptions.LineNumbers | GutterOptions.Folding], flags);
        // The editor's gutter shows the number of its line, then the fold glyph's column, and it is gone when Alt+L hides it. The
        // declined key typed nothing: the title has no star.
        Assert.Equal(" 1 ▾ # Guide", screens[1].Text(0));
        Assert.Equal(" 1 ▾ # Guide", screens[3].Text(0));
        Assert.Contains("[edit]", screens[4].Text(28), StringComparison.Ordinal);
        Assert.Equal("▾▌# Guide", screens[4].Text(0));
        Assert.Equal(" 1 ▾ # Guide", screens[6].Text(0));
    }

    [Fact]
    public void The_choice_carries_across_Alt_E_in_both_directions()
    {
        OpenedFile file = Opened("guide.md", Blocks);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            30,
            new DisplayOptions(),
            (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt)).Screens;

        // Hidden in view mode, hidden in edit mode, and hidden again back in view mode.
        Assert.Equal("▾▌Guide", screens[1].Text(0));
        Assert.Equal("▾▌# Guide", screens[2].Text(0));
        Assert.Equal("▾▌Guide", screens[3].Text(0));
    }

    [Fact]
    public void A_window_of_the_run_shows_the_choice_that_an_earlier_window_of_the_run_made()
    {
        OpenedFile file = Opened("guide.md", Blocks);
        var display = new DisplayOptions();

        RunNumbered(file, 40, 30, display, (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey));
        Assert.False(display.LineNumbers);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            30,
            display,
            (_, window) => Assert.False(window.Editor.ShowLineNumbers)).Screens;

        Assert.Equal("▾▌Guide", screens[0].Text(0));
    }

    [Fact]
    public void An_edit_that_adds_a_tenth_line_widens_the_gutter_to_two_digits()
    {
        OpenedFile file = Opened("notes.md", Small);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            12,
            new DisplayOptions(),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.PlaceCaret(Small.Length, null),
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt)).Screens;

        Assert.Equal("1 ▾ Install", screens[0].Text(0));
        Assert.EndsWith("10 lines", screens[^1].Text(MessageRow), StringComparison.Ordinal);
        Assert.Equal(" 1 ▾ Install", screens[^1].Text(0));
    }

    [Fact]
    public void The_view_caret_lands_after_the_gutter_and_the_fold_glyph()
    {
        OpenedFile file = Opened("guide.md", Blocks);
        var positions = new List<Point>();

        RunNumbered(
            file,
            40,
            30,
            new DisplayOptions(),
            (_, window) => window.View.PlaceCaret(2, null),
            (_, window) => positions.Add(window.View.CursorScreenPosition),
            (_, window) => window.NewKeyDownEvent(MainWindow.LineNumbersKey),
            (_, window) => positions.Add(window.View.CursorScreenPosition));

        // The caret is on the G of Guide. With the gutter it is at column 3 + 2 (the fold glyph's two columns), and without it at 2.
        Assert.Equal(new Point(5, 0), positions[0]);
        Assert.Equal(new Point(2, 0), positions[1]);
    }

    [Fact]
    public void A_window_made_without_display_options_shows_the_line_numbers()
    {
        OpenedFile file = Opened("notes.md", Small);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { });
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();

        TerminalScreen screen = TerminalHarness.RunWindow(app, window, 40, 12, () => { })[^1];

        Assert.Equal("1 ▾ Install", screen.Text(0));
    }

    // In edit mode the view keeps the document it last showed, and its gutter is still drawn when a reload has shortened the buffer.
    [Fact]
    public void A_reload_in_edit_mode_draws_with_the_views_old_document_and_the_view_then_numbers_the_new_one()
    {
        OpenedFile file = Opened("long.md", Long);

        List<TerminalScreen> screens = RunNumbered(
            file,
            40,
            20,
            new DisplayOptions(),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) =>
            {
                File.WriteAllText(file.Path, "# Short\n");
                window.CheckExternalChange();
            },
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt)).Screens;

        Assert.Equal("1 ▾ Short", screens[^1].Text(0));
    }

    // The window of the line-number tests: the display choices the test gives, and the steps of the test.
    private static Session RunNumbered(OpenedFile file, int width, int height, DisplayOptions display, params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { }, display: display);
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            height,
            steps.Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window, host);
    }
}
