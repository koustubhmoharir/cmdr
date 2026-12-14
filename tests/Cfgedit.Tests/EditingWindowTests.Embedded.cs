using Cfgedit.Core;
using Cfgedit.Tui;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Cfgedit.Tests;

/// <summary>
/// The embedded window, as a tab of a host shows it (see <see cref="TabConfigEditor"/>): the forced schema and the host's checks, no schema
/// picker, the file's label on the detail line, F4 going back to the tab with no field open, Ctrl+O browsing and Ctrl+Q quitting as in a tab, and
/// the hints and the palette with the back command.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string EmbeddedText = "{\n  \"a\": \"x\"\n}";

    // The embedded hints at 120 columns: the left part keeps Browse files, and the right part is the back key, the palette's and the quit key.
    private const string EmbeddedRightHint = "F4 Back to commands  ^F1 Commands  ^Q Quit";

    /// <summary>
    /// Opens the document in a tab of a host window, in the first step, and runs the steps after it. The tab's editor is the one the steps see as
    /// <see cref="TabFixture.Window"/>.
    /// </summary>
    private static List<TerminalScreen> RunEmbedded(int width, int height, IConfigCheck[]? checks, params Action<TabFixture>[] steps)
    {
        Action<TabFixture> open = fixture => fixture.Open(fixture.Write(EmbeddedText), checks ?? []);
        return TabFixture.Run(width, height, [open, .. steps]);
    }

    // The rows of the screen, one per line, so that a failed assertion shows the whole screen.
    private static string AllText(TerminalScreen screen) =>
        string.Join("\n", Enumerable.Range(0, screen.Cells.Count).Select(screen.Text));

    // Whether any row of the screen contains the text.
    private static bool AnyRowHas(TerminalScreen screen, string text) => AllText(screen).Contains(text, StringComparison.Ordinal);

    [Fact]
    public void Embedded_detail_line_starts_with_the_file_label_then_the_format_and_the_forced_schema()
    {
        List<TerminalScreen> screens = RunEmbedded(100, 24, null);

        string screen = AllText(screens[^1]);
        Assert.Contains("config.json  [jsonc] schema: app", screen, StringComparison.Ordinal);
        Assert.Contains("schema: app", screen, StringComparison.Ordinal);
    }

    [Fact]
    public void Embedded_right_part_of_the_hints_is_Back_to_the_tab_then_the_palette_then_Quit()
    {
        List<TerminalScreen> screens = RunEmbedded(120, 24, null);

        Assert.EndsWith(EmbeddedRightHint, screens[^1].Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void Embedded_tree_hints_keep_Open_file_and_have_no_schema_key()
    {
        List<TerminalScreen> screens = RunEmbedded(120, 24, null);

        Assert.Contains("^O Browse", screens[^1].Text(23), StringComparison.Ordinal);
        Assert.DoesNotContain("^K", screens[^1].Text(23), StringComparison.Ordinal);
        Assert.DoesNotContain("Schema", screens[^1].Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void Embedded_Ctrl_K_opens_no_schema_picker()
    {
        RunEmbedded(100, 24, null, fixture =>
        {
            using var dialog = new DialogWatch(fixture.App, "the schema picker", view => !ReferenceEquals(view, fixture.Root), null, null);
            Keys(fixture.Window, Key.K.WithCtrl);
            dialog.Finish(expectOpened: false);
        });
    }

    [Fact]
    public void Embedded_F4_with_no_field_open_asks_to_go_back_in_the_tree()
    {
        int backs = 0;
        TabFixture? tab = null;
        RunEmbedded(100, 24, null, fixture =>
        {
            tab = fixture;
            fixture.Window.BackRequested += () => backs++;
            Keys(fixture.Window, Key.F4);
        });

        Assert.Equal(1, backs);
        Assert.Equal([false], tab!.Closed);
    }

    [Fact]
    public void Embedded_F4_with_no_field_open_asks_to_go_back_in_the_table()
    {
        int backs = 0;
        TabFixture? tab = null;
        RunEmbedded(100, 24, null, fixture =>
        {
            tab = fixture;
            fixture.Window.BackRequested += () => backs++;
            Keys(fixture.Window, new Key('T'), Key.F4);
        });

        Assert.Equal(1, backs);
        Assert.Equal([false], tab!.Closed);
    }

    [Fact]
    public void Embedded_F4_with_no_field_open_asks_to_go_back_in_the_text_mode()
    {
        int backs = 0;
        TabFixture? tab = null;
        RunEmbedded(100, 24, null, fixture =>
        {
            tab = fixture;
            fixture.Window.BackRequested += () => backs++;
            Keys(fixture.Window, Key.E.WithCtrl, Key.F4);
        });

        Assert.Equal(1, backs);
        Assert.Equal([false], tab!.Closed);
    }

    [Fact]
    public void Embedded_F4_in_an_open_field_is_the_multi_line_editor_and_does_not_go_back()
    {
        int backs = 0;
        TabFixture? tab = null;
        RunEmbedded(100, 24, null, fixture =>
        {
            tab = fixture;
            fixture.Window.BackRequested += () => backs++;
            Keys(fixture.Window, Key.CursorDown, Key.Enter);
            using var dialog = new DialogWatch(fixture.App, "the multi-line editor", view => view is MultilineEditor, null, "OK");
            Keys(fixture.Window, Key.F4);
            dialog.Finish();
        });

        Assert.Equal(0, backs);
        Assert.Empty(tab!.Closed);
    }

    [Fact]
    public void Embedded_palette_lists_Back_to_the_tab_on_F4_and_Quit_as_in_a_tab()
    {
        string? backRow = null;
        string? quitRow = null;
        string? openRow = null;
        RunEmbedded(100, 40, null, fixture =>
        {
            using var palette = WatchPalette(fixture.App, top =>
            {
                TerminalScreen screen = TerminalHarness.Snapshot(fixture.App, top, 100, 40);
                backRow = PaletteRow(screen, "Back to commands");
                quitRow = PaletteRow(screen, "Quit");
                openRow = PaletteRow(screen, "Browse files");
                fixture.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            Keys(fixture.Window, CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotNull(backRow);
        Assert.EndsWith("F4", backRow, StringComparison.Ordinal);
        Assert.NotNull(quitRow);
        Assert.EndsWith("^Q", quitRow, StringComparison.Ordinal);
        Assert.NotNull(openRow);
    }

    [Fact]
    public void Embedded_Ctrl_O_browses_through_the_host_as_in_a_tab()
    {
        TabFixture? tab = null;
        RunEmbedded(100, 24, null, fixture =>
        {
            tab = fixture;
            Keys(fixture.Window, Key.O.WithCtrl);
        });

        Assert.Equal(1, tab!.Host.BrowseCount);
        Assert.Empty(tab.Closed);
    }

    [Fact]
    public void Embedded_Ctrl_Q_quits_through_the_host_and_leaves_the_editor_open()
    {
        TabFixture? tab = null;
        RunEmbedded(100, 24, null, fixture =>
        {
            tab = fixture;
            Keys(fixture.Window, Key.Q.WithCtrl);
            Assert.NotNull(fixture.Editor.Session);
        });

        Assert.Equal(1, tab!.Host.QuitCount);
        Assert.Empty(tab.Closed);
    }

    [Fact]
    public void Embedded_host_check_problem_is_in_the_title_and_on_the_detail_line()
    {
        Action<TabFixture> open = fixture =>
        {
            var check = new FakeHostCheck(fixture.Schema.AbsoluteUri, new ConfigCheckProblem(ConfigCheckSeverity.Error, "bad value", "/a"));
            fixture.Open(fixture.Write(EmbeddedText), check);
            Keys(fixture.Window, Key.CursorDown);
        };

        List<TerminalScreen> screens = TabFixture.Run(80, 24, open);

        Assert.True(AnyRowHas(screens[^1], "schema: app ✗ 1"));
        Assert.True(AnyRowHas(screens[^1], "fake: bad value"));
    }
}
