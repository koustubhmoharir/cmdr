using System.Text;
using Mdedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The main window as drawn in its tab: the rendered lines from the top row, the message line with the heading path and, at its right, the mode
/// and the scroll position, the key hints, and the keys that quit, browse and are swallowed.
/// </summary>
[Collection("Terminal GUI")]
public sealed partial class MainWindowTests : IDisposable
{
    private const string Small = "# Install\n\nIntro text.\n\n## Linux\n\n- step one\n- step two\n";

    // A longer document, so that the view scrolls: the rows of its headings are 0, 4 (Linux) and 9 (Windows) at width 40.
    private const string Long = "# Install\n\nIntro text.\n\n## Linux\n\n- step one\n- step two\n\n## Windows\n\n- item a\n- item b\n- item c\n- item d\n- item e\n- item f\n";

    private readonly List<string> _folders = [];

    [Fact]
    public void At_40_by_12_the_content_starts_at_row_0_and_column_0_with_no_border()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(file, 40, 12).Screens[0];

        // No border anywhere: the content has no rounded corners or vertical rules.
        Assert.All(
            Enumerable.Range(0, screen.Cells.Count).SelectMany(row => screen.Cells[row]),
            cell => Assert.DoesNotContain(cell.Grapheme, new[] { "\u256D", "\u2502", "\u2570", "\u256E", "\u256F" }));
        // The content is 40 columns wide, from column 0. A heading has its fold glyph before its text.
        Assert.Equal(Row("\u25BE\u258CInstall"), screen.Line(0));
        Assert.Equal(Row("  Intro text."), screen.Line(2));
        Assert.Equal(Row("\u25BE Linux"), screen.Line(4));
        Assert.Equal(Row("  \u2022 step one"), screen.Line(6));
    }

    [Fact]
    public void The_message_line_shows_the_mode_and_the_caret_position_and_the_line_count_and_follows_the_edits()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.PlaceCaret(0, null),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => Type(window, "X"),
            (_, window) => window.NewKeyDownEvent(Key.Enter),
            (_, window) => window.NewKeyDownEvent(Key.CursorDown));
        List<TerminalScreen> screens = session.Screens;

        // The line count is the buffer's: the empty line after the last newline is one of the 9 lines of the file. The view's caret at the
        // start is on the heading's text (the "#" is markup), so the editor opens at column 3, and X goes in before "Install".
        Assert.Equal(Status("§ Install", "All  9 lines"), screens[1].Line(MessageRow));
        Assert.Equal(Status(string.Empty, "[edit]  1:3  9 lines"), screens[2].Line(MessageRow));
        Assert.Equal(Status(string.Empty, "[edit]  1:4  9 lines"), screens[3].Line(MessageRow));
        // Enter adds a line, which the count shows at once, and the caret moves to the start of the new line.
        Assert.Equal(Status(string.Empty, "[edit]  2:1  10 lin…"), screens[4].Line(MessageRow));
        Assert.Equal(Status(string.Empty, "[edit]  3:1  10 lin…"), screens[5].Line(MessageRow));
        // The star is the session's dirty state: the typed text differs from the file.
        Assert.True(session.Window.Dirty);
    }

    [Fact]
    public void The_position_says_1_line_for_a_one_line_document()
    {
        OpenedFile file = Opened("notes.md", "Just text.");

        TerminalScreen screen = Run(file, 40, 12).Screens[0];

        Assert.Equal(Status(string.Empty, "All  1 line"), screen.Line(MessageRow));
    }

    [Fact]
    public void A_narrow_window_cuts_the_position_on_the_message_line_and_keeps_the_content_rows()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(
            file,
            20,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt)).Screens[^1];

        // The position with its mode is 20 columns, the right part takes at most half the line, so it is cut to its first 10 columns, and the
        // left text has none left: the message line is the cut position alone.
        Assert.Equal("[edit]  1…".PadLeft(20), screen.Line(MessageRow));
        // The window is in edit mode, so the first row shows the heading's source with its fold glyph.
        Assert.Equal("▾▌# Install", screen.Text(0));
    }

    [Fact]
    public void The_message_line_shows_the_heading_path_and_All_when_the_document_fits()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(file, 40, 12).Screens[0];

        Assert.Equal(Status("§ Install", "All  9 lines"), screen.Line(MessageRow));
    }

    [Fact]
    public void The_message_line_is_a_band_with_the_heading_path_in_the_status_colours()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(file, 40, 12).Screens[0];

        // Every cell of the row is on the band, the padding included, and the path is in the status text colour, not bold.
        Assert.All(screen.Cells[10], cell => Assert.Equal(MdColors.StatusBackground, cell.Attribute.Background));
        Assert.All(screen.Cells[10], cell => Assert.Equal(MdColors.StatusText, cell.Attribute.Foreground));
        Assert.All(screen.Cells[10], cell => Assert.False(cell.Attribute.Style.HasFlag(TextStyle.Bold)));
    }

    [Fact]
    public void A_message_on_the_band_is_bold_in_the_status_text_colour_or_the_error_colour()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(
            file,
            40,
            12,
            (_, window) => window.ShowMessage("Copied text", error: false),
            (_, window) => window.ShowMessage("Too large to copy", error: true)).Screens[^1];

        // The last message is the error: its text is bold in the error colour, on the band, and the padding is on the band too.
        Assert.Equal(Status("Too large to copy", "All  9 lines"), screen.Line(MessageRow));
        Assert.All(screen.Cells[10], cell => Assert.Equal(MdColors.StatusBackground, cell.Attribute.Background));
        Assert.All(screen.Cells[10].Take(17), cell => Assert.Equal(MdColors.Error, cell.Attribute.Foreground));
        Assert.All(screen.Cells[10].Take(17), cell => Assert.True(cell.Attribute.Style.HasFlag(TextStyle.Bold)));
    }

    [Fact]
    public void An_empty_status_in_edit_mode_is_still_a_band_and_gets_no_marker()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(file, 40, 12, (_, window) => window.NewKeyDownEvent(Key.E.WithAlt)).Screens[^1];

        Assert.Equal(Status(string.Empty, "[edit]  1:3  9 lines"), screen.Line(MessageRow));
        Assert.All(screen.Cells[10], cell => Assert.Equal(MdColors.StatusBackground, cell.Attribute.Background));
    }

    [Fact]
    public void The_hints_line_shows_Source_Save_Find_and_Copy_at_the_left_and_Quit_at_the_right_edge()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(file, 40, 12).Screens[0];

        // At 40 columns the palette's key and the quit key take 21 columns, and the gap two more, so the row is cut inside Read; the cut keeps its
        // first characters.
        Assert.Equal(Status("Alt+E Source  Al…", "^F1 Commands  ^Q Quit"), screen.Text(11));
    }

    [Theory]
    [InlineData("notes.md")]
    [InlineData("notes.adoc")]
    public void Read_mode_is_hinted_after_the_source_key_in_view_and_edit_mode_of_Markdown_and_AsciiDoc(string name)
    {
        OpenedFile file = Opened(name, Small);

        Session session = Run(
            file,
            120,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Contains("Alt+E Source  Alt+R Read", session.Screens[0].Text(11), StringComparison.Ordinal);
        Assert.Contains("Alt+E View  Alt+R Read", session.Screens[1].Text(11), StringComparison.Ordinal);
        Assert.Contains("Alt+E Source  Alt+R Read", session.Screens[^1].Text(11), StringComparison.Ordinal);
    }

    [Fact]
    public void The_heading_path_is_the_chain_of_headings_above_the_top_line_and_a_deeper_section_replaces_its_level()
    {
        OpenedFile file = Opened("notes.md", Long);

        // 10 rows: an 8-row view, short enough for the document to scroll three wheel steps.
        List<TerminalScreen> screens = Run(
            file,
            40,
            10,
            (_, window) => window.View.HandleMouse(new Mouse { Flags = MouseFlags.WheeledDown }),
            (_, window) => window.View.HandleMouse(new Mouse { Flags = MouseFlags.WheeledDown }),
            (_, window) => window.View.HandleMouse(new Mouse { Flags = MouseFlags.WheeledDown })).Screens;

        // The blank line after the intro belongs to Install, so the path after one wheel is Install alone. The first step (6 lines down)
        // is under Linux, and the Windows heading (9 lines down) replaces Linux, which has the same level.
        Assert.DoesNotContain("Linux", screens[0].Text(9), StringComparison.Ordinal);
        Assert.Equal("\u00A7 Install", MessageLeft(screens[1], 8));
        Assert.Equal("\u00A7 Install \u203A Linux", MessageLeft(screens[2], 8));
        Assert.Equal("\u00A7 Install \u203A Windows", MessageLeft(screens[3], 8));
    }

    [Fact]
    public void The_message_line_shows_a_percentage_in_the_middle_and_Bot_at_the_end()
    {
        OpenedFile file = Opened("notes.md", Long);

        List<TerminalScreen> screens = Run(
            file,
            40,
            12,
            (_, window) => window.View.HandleMouse(new Mouse { Flags = MouseFlags.WheeledDown }),
            (_, window) =>
            {
                for (int i = 0; i < 10; i++)
                {
                    window.View.HandleMouse(new Mouse { Flags = MouseFlags.WheeledDown });
                }
            }).Screens;

        // The position is at the right of the message line, before the line count of the document (18 buffer lines: 17 of text and the empty one
        // after the last newline).
        Assert.EndsWith("Top  18 lines", screens[0].Text(MessageRow), StringComparison.Ordinal);
        Assert.EndsWith("%  18 lines", screens[1].Text(MessageRow), StringComparison.Ordinal);
        Assert.EndsWith("Bot  18 lines", screens[2].Text(MessageRow), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 20, 8, "Top")]
    [InlineData(5, 8, 8, "All")]
    [InlineData(3, 20, 8, "25%")]
    [InlineData(12, 20, 8, "Bot")]
    [InlineData(4, 4, 8, "All")]
    public void The_scroll_position_is_All_Top_Bot_or_a_percentage(int top, int lines, int page, string expected)
    {
        Assert.Equal(expected, MainWindow.ScrollPosition(top, lines, page));
    }

    [Fact]
    public void A_message_replaces_the_status_until_its_expiry_and_the_next_key_clears_it()
    {
        OpenedFile file = Opened("notes.md", Small);
        Action? expire = null;
        var delays = new List<TimeSpan>();

        List<TerminalScreen> screens = RunScheduled(
            file,
            40,
            12,
            (delay, action) =>
            {
                delays.Add(delay);
                expire = action;
                return () => { };
            },
            (_, window) => window.ShowMessage("Copied text", error: false),
            (_, _) => expire!(),
            (_, window) => window.ShowMessage("Too large to copy", error: true),
            (_, window) => window.NewKeyDownEvent(Key.CursorDown)).Screens;

        // The message replaces the heading path on the left, and the position stays at the right while a message shows.
        Assert.Equal(Status("Copied text", "All  9 lines"), screens[1].Line(MessageRow));
        Assert.Equal(Status("§ Install", "All  9 lines"), screens[2].Line(MessageRow));
        Assert.Equal(Status("Too large to copy", "All  9 lines"), screens[3].Line(MessageRow));
        Assert.Equal(Status("§ Install", "All  9 lines"), screens[4].Line(MessageRow));
        Assert.Equal([MainWindow.MessageDuration, MainWindow.MessageDuration], delays);
    }

    [Fact]
    public void Ctrl_Q_asks_the_host_to_quit_and_opens_no_file()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(file, 40, 12, (_, window) => window.NewKeyDownEvent(Key.Q.WithCtrl));

        Assert.Equal(1, session.Host.QuitCount);
        Assert.Empty(session.Host.Navigations);
    }

    [Fact]
    public void At_80_columns_the_hints_are_Source_Read_Save_Find_and_Copy_and_Fold_cut_inside_its_name_and_Quit_at_the_right_edge()
    {
        OpenedFile file = Opened("notes.md", Small);

        TerminalScreen screen = Run(file, 80, 12).Screens[0];

        // The palette's key and the quit key take 21 of the 80 columns, and the gap two, so the left part has 56: Fold is cut inside its name.
        Assert.Equal("Alt+E Source  Alt+R Read  ^S Save  ^F Find  ^C Copy  Alt…  ^F1 Commands  ^Q Quit", screen.Text(11));
    }

    [Fact]
    public void Esc_is_swallowed_and_the_window_keeps_running()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(file, 40, 12, (_, window) => window.NewKeyDownEvent(Key.Esc));

        Assert.Equal(0, session.Host.QuitCount);
        Assert.Equal(Status("§ Install", "All  9 lines"), session.Screens[^1].Line(MessageRow));
    }

    [Fact]
    public void Ctrl_O_asks_the_host_to_browse_and_the_document_stays_as_it_is()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = Run(file, 40, 12, (_, window) => window.NewKeyDownEvent(Key.O.WithCtrl));

        Assert.Equal(1, session.Host.BrowseCount);
        Assert.Empty(session.Host.Navigations);
        Assert.False(session.Window.Dirty);
    }

    // ----- Helpers -----

    // The display choices of the windows that the existing tests make: the line numbers are off, so that their screens keep the layout they
    // assert. The line-number tests (MainWindowTests.LineNumbers.cs) use the default, or the choices they set.
    private static DisplayOptions NoLineNumbers() => new() { LineNumbers = false };

    // A content row of the 40-column window: the text at the left edge (no border), padded to the full width.
    private static string Row(string inner) => inner.PadRight(40);

    // A bar row of the 40-column window (the title bar or the hints): the left text, then the right text at the edge.
    private static string Status(string left, string right) => left + new string(' ', 40 - left.Length - right.Length) + right;

    private OpenedFile Opened(string name, string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"mdedit-window-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return MdeditHost.Load(path);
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

    private static Session Run(OpenedFile file, int width, int height, params Action<IApplication, MainWindow>[] steps) =>
        RunScheduled(file, width, height, (_, _) => () => { }, steps);

    // The window in its tab's host, shown in view mode as the tests have always seen it: a tab opens in read mode, and the rig leaves it for
    // view mode (see ShowEditableView). The window's schedule is the test's, and each scheduled action is kept for the test to run.
    private static Session RunScheduled(
        OpenedFile file,
        int width,
        int height,
        Func<TimeSpan, Action, Action> schedule,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, schedule, display: NoLineNumbers(),
            language: file.Path.EndsWith(".adoc", StringComparison.Ordinal) ? DocumentLanguage.Asciidoc : DocumentLanguage.Markdown);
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

    private sealed record Session(List<TerminalScreen> Screens, MainWindow Window, FakeEditorHost Host);
}
