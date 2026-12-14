using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tests;

/// <summary>
/// The main window as drawn in a tab of a host and nested in one, and the checks of its constructor. A tab has no title bar: the tree starts on the
/// first row, and the detail line's right part carries the format and, in text mode, the caret place. Nested, the title bar is drawn instead.
/// </summary>
[Collection("Terminal GUI")]
public sealed class MainWindowTests : IDisposable
{
    private const string JsonText = "{\n  \"name\": \"web\",\n  \"port\": 8080\n}";

    private const string XmlText =
        "<configuration>\n  <appSettings>\n    <add key=\"a\" value=\"1\"/>\n    <add key=\"b\" value=\"2\"/>\n  </appSettings>\n</configuration>";

    // The nested window's quit key goes back to its host (see HostName).
    private const string HostName = "cmdr";

    private readonly List<string> _folders = [];

    [Fact]
    public void Nested_at_80_by_24_the_title_bar_has_the_format_tag_the_tree_starts_below_it_and_the_detail_and_hints_are_on_the_last_rows()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = RunNested(file, 80, 24, null).Screens[0];

        Assert.StartsWith("settings.json ▾ [jsonc]", screen.Text(0), StringComparison.Ordinal);
        Assert.StartsWith("▾ $ {…} (2)", screen.Text(1), StringComparison.Ordinal);
        Assert.Equal("$  object", screen.Text(22).TrimEnd());
        Assert.EndsWith("^Q Back to cmdr", screen.Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_tab_at_80_by_24_the_tree_starts_on_the_first_row_and_the_detail_line_has_the_format_at_its_right()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = Run(file, 80, 24, null).Screens[0];

        Assert.StartsWith("▾ $ {…} (2)", screen.Text(0), StringComparison.Ordinal);
        Assert.StartsWith("$  object", screen.Text(22), StringComparison.Ordinal);
        Assert.EndsWith("[jsonc]", screen.Text(22).TrimEnd(), StringComparison.Ordinal);
        Assert.EndsWith("^Q Quit", screen.Text(23).TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_tab_at_120_the_hints_name_the_browse_key()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = Run(file, 120, 24, null).Screens[0];

        Assert.Contains("^O Browse", screen.Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_tab_at_40_by_12_the_quit_key_stays_on_the_hints_row_and_the_detail_line_keeps_the_format()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = Run(file, 40, 12, null).Screens[0];

        Assert.EndsWith("^Q Quit", screen.Text(11).TrimEnd(), StringComparison.Ordinal);
        Assert.EndsWith("[jsonc]", screen.Text(10).TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_detail_line_shows_the_caret_place_and_the_line_count_in_text_mode()
    {
        OpenedFile file = Open("settings.json", JsonText);

        List<TerminalScreen> screens = Run(
            file,
            80,
            24,
            null,
            (_, window) => window.NewKeyDownEvent(Key.T.WithCtrl),
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.NewKeyDownEvent(Key.End)).Screens;

        Assert.EndsWith("[jsonc] [text]  1:1  4 lines", screens[2].Text(22), StringComparison.Ordinal);
        Assert.EndsWith("[jsonc] [text]  2:17  4 lines", screens[4].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void Nested_in_text_mode_the_title_bar_shows_the_caret_place_and_the_detail_line_keeps_no_place()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = RunNested(file, 80, 24, null, (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl)).Screens[^1];

        Assert.Contains("1:1  4 lines", screen.Text(0), StringComparison.Ordinal);
        Assert.DoesNotContain("4 lines", screen.Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void The_detail_line_shows_the_path_and_kind_of_a_json_key_and_then_of_its_value_without_the_value()
    {
        OpenedFile file = Open("settings.json", JsonText);

        List<TerminalScreen> screens = Run(
            file,
            80,
            24,
            null,
            (_, window) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.NewKeyDownEvent(Key.CursorRight)).Screens;

        Assert.StartsWith("$.name  key", screens[1].Text(22), StringComparison.Ordinal);
        Assert.EndsWith("[jsonc]", screens[1].Text(22), StringComparison.Ordinal);
        Assert.StartsWith("$.name  string", screens[2].Text(22), StringComparison.Ordinal);
        Assert.EndsWith("[jsonc]", screens[2].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void The_detail_line_shows_the_xpath_like_path_of_an_xml_element_and_of_its_attribute_value_with_the_ordinal()
    {
        OpenedFile file = Open("app.config", XmlText);

        List<TerminalScreen> screens = Run(
            file,
            80,
            24,
            null,
            (_, window) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.NewKeyDownEvent(Key.CursorDown),
            (_, window) => window.NewKeyDownEvent(Key.End),
            (_, window) => window.NewKeyDownEvent(Key.CursorLeft)).Screens;

        Assert.StartsWith("/configuration/appSettings/add[2]  element", screens[3].Text(22), StringComparison.Ordinal);
        // End goes to the empty element's summary, the last part; Left goes back to the last attribute value.
        Assert.StartsWith("/configuration/appSettings/add[2]  element", screens[4].Text(22), StringComparison.Ordinal);
        Assert.StartsWith("/configuration/appSettings/add[2]/@value  attribute", screens[5].Text(22), StringComparison.Ordinal);
        Assert.EndsWith("[xml]", screens[5].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void The_detail_line_is_drawn_on_the_bar_band_and_a_status_message_is_bold_in_the_text_colour()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = Run(file, 80, 24, null, (_, window) => window.NewKeyDownEvent(Key.S.WithCtrl)).Screens[^1];

        // The save of a clean document shows its message on the detail line in the bold text colour of the bar.
        Attribute message = screen.Cells[22][0].Attribute;
        Assert.Equal("S", screen.Cells[22][0].Grapheme);
        Assert.Equal(BarColors.Background, message.Background);
        Assert.Equal(BarColors.Text, message.Foreground);
        Assert.True(message.Style.HasFlag(TextStyle.Bold));

        // The right part is on the same band and plain.
        Attribute right = screen.Cells[22][79].Attribute;
        Assert.Equal(BarColors.Background, right.Background);
        Assert.False(right.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void The_detail_line_text_is_plain_on_the_bar_band_when_no_message_is_shown()
    {
        OpenedFile file = Open("settings.json", JsonText);

        TerminalScreen screen = Run(file, 80, 24, null).Screens[0];

        Attribute plain = screen.Cells[22][0].Attribute;
        Assert.Equal("$", screen.Cells[22][0].Grapheme);
        Assert.Equal(BarColors.Background, plain.Background);
        Assert.Equal(BarColors.Text, plain.Foreground);
        Assert.False(plain.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void A_save_error_is_drawn_on_the_detail_line_in_the_error_colour_and_bold()
    {
        string folder = Path.Combine(Path.GetTempPath(), "cfg-missing-" + Guid.NewGuid().ToString("N")[..8]);
        string path = Path.Combine(folder, "new.json");
        var file = new OpenedFile(path, DocumentFile.CreateNew(path, Formats.FromName("json")!, null));

        TerminalScreen screen = Run(file, 80, 24, null, (_, window) => window.NewKeyDownEvent(Key.S.WithCtrl)).Screens[^1];

        Attribute error = screen.Cells[22][0].Attribute;
        Assert.Equal(StatusColors.Error, error.Foreground);
        Assert.Equal(BarColors.Background, error.Background);
        Assert.True(error.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void In_a_tab_Ctrl_O_asks_the_host_to_browse_and_Ctrl_Q_asks_the_host_to_quit()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, window) => window.NewKeyDownEvent(Key.O.WithCtrl),
            (_, window) => window.NewKeyDownEvent(Key.Q.WithCtrl));

        var host = (FakeEditorHost)session.Window.EditorHost!;
        Assert.Equal(1, host.BrowseCount);
        Assert.Equal(1, host.QuitCount);
    }

    [Fact]
    public void A_window_with_neither_a_host_nor_a_host_name_is_refused()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Assert.Throws<ArgumentException>(() => new MainWindow(file, host: null));
    }

    [Fact]
    public void A_window_with_both_a_host_and_a_host_name_is_refused()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Assert.Throws<ArgumentException>(() => new MainWindow(file, new FakeEditorHost(null!), hostName: HostName));
    }

    [Fact]
    public void A_nested_window_with_a_back_to_label_is_refused()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Assert.Throws<ArgumentException>(() => new MainWindow(file, host: null, hostName: HostName, backTo: "Back", fileLabel: "settings.json"));
    }

    // ----- Helpers -----

    private OpenedFile Open(string name, string text)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cfg-{Guid.NewGuid():N}"[..16]);
        Directory.CreateDirectory(dir);
        _folders.Add(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return new OpenedFile(path, DocumentFile.Open(path, Formats.ForPath(name)!));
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

    /// <summary>Runs the window in a tab of a host, with a fake host whose Quit stops it.</summary>
    private static Session Run(
        OpenedFile file,
        int width,
        int height,
        Func<TimeSpan, Action, Action>? schedule,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, schedule);
        host.Window = window;
        return Drive(app, window, width, height, steps);
    }

    /// <summary>Runs the window nested in a host, as the hosted editor shows it: the title bar is drawn, and Ctrl+Q goes back to the host.</summary>
    private static Session RunNested(
        OpenedFile file,
        int width,
        int height,
        Func<TimeSpan, Action, Action>? schedule,
        params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        using var window = new MainWindow(file, host: null, schedule, hostName: HostName);
        return Drive(app, window, width, height, steps);
    }

    private static Session Drive(IApplication app, MainWindow window, int width, int height, Action<IApplication, MainWindow>[] steps)
    {
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            width,
            height,
            steps.Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window);
    }

    private sealed record Session(List<TerminalScreen> Screens, MainWindow Window);
}
