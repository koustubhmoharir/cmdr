using System.Text;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Point = System.Drawing.Point;

namespace Mdedit.Tests;

/// <summary>
/// The links of the window: the message line shows the caret's link URL, Tab and Shift+Tab move between links with their messages, Ctrl+Enter and a
/// Ctrl+click follow a link (an anchor goes to its heading in the window, an external URL is copied, and a file is handed to the host to open),
/// and Alt+Left and Alt+Right, like Ctrl+H and Ctrl+L in read mode, ask the host for the previous and the next place. Dialogs are answered by
/// <see cref="DialogWatch"/>.
/// </summary>
public sealed partial class MainWindowTests
{
    // Four links: two anchors, an external URL and a mailto, and the section that hides the third is folded in some tests.
    private const string Linked = "# Guide\n\nSee [one](https://a.example) and [two](#guide).\n\n## Section\n\nMore [three](mailto:x@y.z) here.\n\n# Last\n\nEnd [four](#section).\n";

    // The file of a file link, with a heading that a fragment names.
    private const string Other = "# Other\n\nIntro.\n\n## Part\n\nPart text.\n";


    [Fact]
    public void The_message_line_shows_the_URL_of_the_link_under_the_caret_and_the_heading_path_off_it()
    {
        OpenedFile file = Opened("notes.md", Linked);

        List<TerminalScreen> screens = RunLinkedWith(
            file,
            steps:
            [
                (_, window) => window.View.PlaceCaret(Index(Linked, "one"), null),
                (_, window) => window.View.PlaceCaret(Index(Linked, "Section"), null),
            ]).Screens;

        Assert.StartsWith("→ https://a.example", screens[1].Text(10), StringComparison.Ordinal);
        Assert.DoesNotContain("→", screens[2].Text(10), StringComparison.Ordinal);
        Assert.StartsWith("§ Guide", screens[2].Text(10), StringComparison.Ordinal);
    }

    [Fact]
    public void Tab_moves_to_the_next_link_and_shows_its_URL()
    {
        OpenedFile file = Opened("notes.md", Linked);

        List<TerminalScreen> screens = RunLinked(file, (_, window) => window.NewKeyDownEvent(Key.Tab)).Screens;

        Assert.StartsWith("→ https://a.example", screens[^1].Text(10), StringComparison.Ordinal);
    }

    [Fact]
    public void Tab_after_the_last_link_wraps_to_the_first_with_its_message()
    {
        OpenedFile file = Opened("notes.md", Linked);

        Session session = RunLinked(
            file,
            (_, window) => window.View.PlaceCaret(Index(Linked, "four"), null),
            (_, window) => window.NewKeyDownEvent(Key.Tab));
        List<TerminalScreen> screens = session.Screens;
        Assert.Equal(Index(Linked, "one"), session.Window.View.CursorOffset);

        Assert.Equal("Wrapped to the first link", MessageLeft(screens[^1]));
    }

    [Fact]
    public void Shift_Tab_before_the_first_link_wraps_to_the_last_with_its_message()
    {
        OpenedFile file = Opened("notes.md", Linked);

        Session session = RunLinked(file, (_, window) => window.NewKeyDownEvent(Key.Tab.WithShift));

        Assert.Equal("Wrapped to the last link", MessageLeft(session.Screens[^1]));
        Assert.Equal(Index(Linked, "four"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void Tab_in_a_document_with_no_link_says_No_links()
    {
        OpenedFile file = Opened("notes.md", Small);

        List<TerminalScreen> screens = RunLinked(file, (_, window) => window.NewKeyDownEvent(Key.Tab)).Screens;

        Assert.Equal("No links", MessageLeft(screens[^1]));
    }

    [Fact]
    public void Ctrl_Enter_on_an_anchor_link_moves_the_caret_to_the_heading()
    {
        OpenedFile file = Opened("notes.md", Linked);

        Session session = RunLinked(
            file,
            (_, window) => window.View.PlaceCaret(Index(Linked, "two"), null),
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Equal(Index(Linked, "Guide"), session.Window.View.CursorOffset);
        Assert.Equal(0, session.Host.QuitCount);
    }

    [Fact]
    public void Ctrl_Enter_on_an_anchor_link_unfolds_the_section_that_hides_the_heading()
    {
        OpenedFile file = Opened("notes.md", Linked);

        Session session = RunLinked(
            file,
            (_, window) => window.View.PlaceCaret(Index(Linked, "Guide"), null),
            (_, window) => window.View.HandleKey(RenderedView.ToggleFoldKey),
            (_, window) => window.View.PlaceCaret(Index(Linked, "four"), null),
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Equal(Index(Linked, "Section"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void An_anchor_to_a_heading_that_does_not_exist_says_so_in_the_error_style()
    {
        OpenedFile file = Opened("notes.md", "# Top\n\nSee [lost](#nowhere).\n");

        Session session = RunLinked(
            file,
            (_, window) => window.View.PlaceCaret(Index("# Top\n\nSee [lost](#nowhere).\n", "lost"), null),
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Equal("No heading #nowhere", MessageLeft(session.Screens[^1]));
        Assert.True(session.Window.Message.HasMessage);
    }

    [Fact]
    public void Ctrl_Enter_on_an_external_link_copies_its_URL_with_OSC_52_and_says_so()
    {
        const string text = "See [site](https://example.com/a).\n";
        OpenedFile file = Opened("notes.md", text);
        var written = new List<string>();

        Session session = RunLinked(
            file,
            (_, window) =>
            {
                window.WriteRaw = written.Add;
                window.View.PlaceCaret(Index(text, "site"), null);
            },
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Equal([Osc52.Build("https://example.com/a")], written);
        Assert.Equal("Copied link: https://exam…", MessageLeft(session.Screens[^1]));
        Assert.Equal(0, session.Host.QuitCount);
    }

    [Fact]
    public void Ctrl_Enter_on_a_link_with_no_destination_says_Empty_link_and_copies_nothing()
    {
        const string text = "See [nothing]().\n";
        OpenedFile file = Opened("notes.md", text);
        var written = new List<string>();

        Session session = RunLinked(
            file,
            (_, window) =>
            {
                window.WriteRaw = written.Add;
                window.View.PlaceCaret(Index(text, "nothing"), null);
            },
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Empty(written);
        Assert.Equal("Empty link", MessageLeft(session.Screens[^1]));
    }

    [Fact]
    public void Ctrl_click_on_an_anchor_link_follows_it_and_a_plain_click_only_places_the_caret()
    {
        OpenedFile file = Opened("notes.md", Linked);

        Session session = RunLinked(
            file,
            (_, window) => window.View.PlaceCaret(Index(Linked, "two"), null),
            (_, window) => window.View.HandleMouse(CaretClick(window.View, MouseFlags.None)),
            (_, window) => window.View.PlaceCaret(Index(Linked, "two"), null),
            (_, window) => window.View.HandleMouse(CaretClick(window.View, MouseFlags.Ctrl)));

        Assert.Equal(Index(Linked, "Guide"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void A_plain_click_on_a_link_leaves_the_caret_on_the_link()
    {
        OpenedFile file = Opened("notes.md", Linked);

        Session session = RunLinked(
            file,
            (_, window) => window.View.PlaceCaret(Index(Linked, "two"), null),
            (_, window) => window.View.HandleMouse(CaretClick(window.View, MouseFlags.None)));

        Assert.Equal(Index(Linked, "two"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void A_file_link_asks_the_host_to_navigate_to_the_file_and_its_heading_and_the_window_stops_nothing()
    {
        string dir = NewFolder();
        string notesPath = Write(dir, "notes.md", "See [other](other.md#part) here.\n");
        Write(dir, "other.md", Other);
        const string text = "See [other](other.md#part) here.\n";

        Session session = RunLinked(
            MdeditHost.Load(notesPath),
            (_, window) => window.View.PlaceCaret(Index(text, "other"), null),
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Equal([(Path.GetFullPath(Path.Combine(dir, "other.md")), (string?)"part")], session.Host.Navigations);
        Assert.Equal(0, session.Host.QuitCount);
    }

    [Fact]
    public void A_file_link_without_a_fragment_asks_the_host_for_the_file_alone()
    {
        string dir = NewFolder();
        const string text = "See [other](other.md) here.\n";
        string notesPath = Write(dir, "notes.md", text);
        Write(dir, "other.md", Other);

        Session session = RunLinked(
            MdeditHost.Load(notesPath),
            (_, window) => window.View.PlaceCaret(Index(text, "other"), null),
            (_, window) => window.NewKeyDownEvent(Key.Enter.WithCtrl));

        Assert.Equal([(Path.GetFullPath(Path.Combine(dir, "other.md")), (string?)null)], session.Host.Navigations);
    }

    [Fact]
    public void Alt_Left_and_Alt_Right_ask_the_host_for_the_previous_and_the_next_place()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = RunLinked(
            file,
            (_, window) => window.NewKeyDownEvent(Key.CursorLeft.WithAlt),
            (_, window) => window.NewKeyDownEvent(Key.CursorRight.WithAlt));

        Assert.Equal([false, true], session.Host.Histories);
        Assert.False(session.Window.Dirty);
    }

    [Fact]
    public void Alt_Right_in_a_view_mode_table_moves_the_column_and_does_not_ask_the_host()
    {
        OpenedFile file = Opened("notes.md", Plain);

        Session session = RunLinkedWith(
            file,
            width: 60,
            height: 14,
            steps: [(_, window) => window.View.PlaceCaret(Index(Plain, "1"), null), (_, window) => window.NewKeyDownEvent(Key.CursorRight.WithAlt)]);

        Assert.Empty(session.Host.Histories);
        Assert.StartsWith("| b | a |", session.Window.Editor.Buffer.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Alt_Left_in_a_read_mode_table_asks_the_host_and_moves_no_column()
    {
        OpenedFile file = Opened("notes.md", Plain);

        Session session = RunLinkedWith(
            file,
            width: 60,
            height: 14,
            steps:
            [
                (_, window) => window.View.PlaceCaret(Index(Plain, "1"), null),
                (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
                (_, window) => window.NewKeyDownEvent(Key.CursorLeft.WithAlt),
            ]);

        Assert.Equal([false], session.Host.Histories);
        Assert.Equal(Plain, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void Ctrl_H_asks_the_host_for_the_previous_place_and_Ctrl_L_the_next_in_read_mode()
    {
        OpenedFile file = Opened("notes.md", Small);

        Session session = RunLinked(
            file,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.H.WithCtrl),
            (_, window) => window.NewKeyDownEvent(Key.L.WithCtrl));

        Assert.Equal([false, true], session.Host.Histories);
    }

    // Backspace, and Ctrl+Backspace, which is how the driver reads a Unix terminal's Ctrl+H (0x08).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Backspace_and_Ctrl_Backspace_ask_the_host_for_the_previous_place_in_read_mode(bool ctrl)
    {
        OpenedFile file = Opened("notes.md", Small);
        Key key = ctrl ? Key.Backspace.WithCtrl : Key.Backspace;

        Session session = RunLinked(
            file,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(key));

        Assert.Equal([false], session.Host.Histories);
    }

    // The window of a link test at a size (40 by 12 by default), with the steps of the test. Its host is told the window's own file, so that a
    // link to a heading of that file goes to the heading.
    private static Session RunLinked(OpenedFile file, params Action<IApplication, MainWindow>[] steps) => RunLinkedWith(file, steps: steps);

    private static Session RunLinkedWith(OpenedFile file, int width = 40, int height = 12, Action<IApplication, MainWindow>[]? steps = null)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app) { WindowPath = file.Path };
        using var window = new MainWindow(file, host, (_, _) => () => { }, MainWindow.LargeFileBytes, display: NoLineNumbers());
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            height,
            (steps ?? []).Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window, host);
    }

    // A file written into a folder of the test, as UTF-8 without a byte order mark; returns its path.
    private static string Write(string dir, string name, string text)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    // A press at the caret's cell, as a click on it would be, with the modifiers given.
    private static Mouse CaretClick(RenderedView view, MouseFlags modifiers) =>
        new() { Flags = MouseFlags.LeftButtonPressed | modifiers, Position = new Point(view.CursorColumn, view.CursorLine - view.TopLine) };
}
