using Cfgedit.Core;
using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Cfgedit.Tests;

/// <summary>
/// Search in text mode, as drawn and as driven through the window: Ctrl+F opens the bar on the row the tree's bar takes, F3 and Shift+F3 move
/// between the matches, Esc closes the bar in the text, the bars close when the mode changes, and the palette lists the text's search commands.
/// The window is shown in a tab, nested, and embedded in a host's tab.
/// </summary>
public sealed partial class EditingWindowTests
{
    // The text's bar has the tree's row: the 80 by 24 screen's row 21, above the detail line (22) and the hints (23).
    private static string BarOf(TerminalScreen screen) => screen.Text(BarRow);

    [Fact]
    public void Ctrl_F_in_text_mode_opens_the_bar_on_the_tree_search_row_and_F3_and_Shift_F3_move_between_the_matches()
    {
        OpenedFile file = Open("settings.json", SearchJson);
        int first = SearchJson.IndexOf("web", StringComparison.Ordinal);
        int second = SearchJson.IndexOf("web", first + 1, StringComparison.Ordinal);
        var selections = new List<int>();
        int bottom = 0;

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (_, w) => Keys(w, Key.F.WithCtrl),
            (_, w) => Type(w, "web"),
            (_, w) => selections.Add(w.TextView.SelectionStart),
            (_, w) => Keys(w, Key.F3),
            (_, w) => selections.Add(w.TextView.SelectionStart),
            (_, w) => Keys(w, Key.F3.WithShift),
            (_, w) =>
            {
                selections.Add(w.TextView.SelectionStart);
                bottom = w.TextView.FrameToScreen().Bottom;
            });

        TerminalScreen typed = session.Screens[3];
        Assert.StartsWith("Find: web", BarOf(typed), StringComparison.Ordinal);
        Assert.Contains("1 of 3", BarOf(typed), StringComparison.Ordinal);
        AssertHints(typed, SearchHints);
        Assert.Equal([first, second, first], selections);
        Assert.Contains("2 of 3", BarOf(session.Screens[5]), StringComparison.Ordinal);
        Assert.Contains("1 of 3", BarOf(session.Screens[^1]), StringComparison.Ordinal);
        Assert.Equal(BarRow, bottom);
    }

    [Fact]
    public void Esc_in_the_text_closes_an_open_bar_and_the_text_takes_its_row_back()
    {
        OpenedFile file = Open("settings.json", SearchJson);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (_, w) => Keys(w, Key.F.WithCtrl),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, Key.Esc));

        Assert.False(BarOf(session.Screens[^1]).StartsWith("Find:", StringComparison.Ordinal));
        Assert.Equal(EditMode.Text, session.Window.Controller.Mode);
        Assert.Equal(SearchJson, ViewText(session));
        Assert.Equal(22, session.Window.TextView.FrameToScreen().Bottom);
    }

    [Fact]
    public void Esc_in_the_text_with_no_bar_open_does_nothing()
    {
        OpenedFile file = Open("settings.json", SearchJson);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.E.WithCtrl), (_, w) => Keys(w, Key.Esc));

        Assert.Equal(EditMode.Text, session.Window.Controller.Mode);
        Assert.Equal(SearchJson, ViewText(session));
        Assert.True(session.Window.TextView.Visible);
    }

    [Fact]
    public void Ctrl_E_from_the_text_search_to_the_tree_closes_the_text_search()
    {
        OpenedFile file = Open("settings.json", SearchJson);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (_, w) => Keys(w, Key.F.WithCtrl),
            (_, w) => Type(w, "web"),
            (_, w) => Keys(w, Key.E.WithCtrl));

        Assert.Equal(EditMode.Tree, session.Window.Controller.Mode);
        Assert.False(BarOf(session.Screens[^1]).StartsWith("Find:", StringComparison.Ordinal));
    }

    [Fact]
    public void Ctrl_E_from_the_tree_search_to_the_text_closes_the_tree_search()
    {
        OpenedFile file = Open("settings.json", SearchJson);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, new Key('/')),
            (_, w) => Type(w, "web"),
            (_, w) => Keys(w, Key.E.WithCtrl));

        Assert.Equal(EditMode.Text, session.Window.Controller.Mode);
        Assert.False(BarOf(session.Screens[^1]).StartsWith("Find:", StringComparison.Ordinal));
        Assert.Equal(SearchJson, ViewText(session));
    }

    [Fact]
    public void A_text_search_keeps_working_when_the_file_changes_on_disk_to_text_that_does_not_parse()
    {
        // A file that parses reloads into the tree, which closes the text's bar, as the reload is a tree document. A file that does not parse
        // stays in text mode, so the bar stays open and searches the new text.
        OpenedFile file = Open("settings.json", SearchJson);
        const string changed = "{\n  \"name\": \"web\",\n  \"hosts\": [\"web\", \"web\", \"web2\", \"web\"";

        int start = -1;
        string text = string.Empty;

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (_, w) => Keys(w, Key.F.WithCtrl),
            (_, w) => Type(w, "web"),
            (_, w) =>
            {
                File.WriteAllText(file.Path, changed);
                w.CheckExternalChange();
            },
            (_, w) => Keys(w, Key.F3),
            (_, w) =>
            {
                start = w.TextView.SelectionStart;
                text = w.TextView.Text;
            });

        Assert.Equal(EditMode.Text, session.Window.Controller.Mode);
        Assert.Equal(changed, text);
        Assert.True(session.Window.TextView.Visible);
        Assert.Contains("Find: web", BarOf(session.Screens[^1]), StringComparison.Ordinal);
        Assert.Contains(" of 5", BarOf(session.Screens[^1]), StringComparison.Ordinal);
        Assert.Equal("web", changed.Substring(start, 3));
    }

    [Fact]
    public void The_text_hints_show_find_and_the_palette_lists_find_find_next_and_find_previous_in_text_mode()
    {
        IReadOnlyList<PaletteCommand> commands = CfgeditHints.TextCommands(null, null);

        Assert.Equal(Key.F.WithCtrl, commands.Single(command => command.Name == "Find").Key);
        Assert.Equal(Key.F3, commands.Single(command => command.Name == "Find next").Key);
        Assert.Equal(Key.F3.WithShift, commands.Single(command => command.Name == "Find previous").Key);
        Assert.Contains("^F Find", CfgeditHints.TextMode.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_from_the_text_search_field_lists_the_text_commands_and_gives_the_focus_to_the_text()
    {
        OpenedFile file = Open("settings.json", SearchJson);
        bool textFocused = false;
        string? findNextRow = null;

        Run(file, 100, 40, null, (app, w) =>
        {
            Keys(w, Key.E.WithCtrl);
            Keys(w, Key.F.WithCtrl);
            using var palette = WatchPalette(app, top =>
            {
                textFocused = w.TextView.HasFocus;
                findNextRow = PaletteRow(TerminalHarness.Snapshot(app, top, 100, 40), "Find next");
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.True(textFocused);
        Assert.NotNull(findNextRow);
        Assert.EndsWith("F3", findNextRow, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_search_works_in_a_tab_nested_in_dbx()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.E.WithCtrl),
            (_, w) => Keys(w, Key.F.WithCtrl),
            (_, w) => Type(w, "x"));

        Assert.Contains("Find: x", AllText(session.Screens[^1]), StringComparison.Ordinal);
        Assert.Contains("1 of 1", AllText(session.Screens[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public void Text_search_works_in_a_tab_embedded_in_a_host()
    {
        List<TerminalScreen> screens = RunEmbedded(
            80,
            24,
            null,
            fixture => Keys(fixture.Window, Key.E.WithCtrl),
            fixture => Keys(fixture.Window, Key.F.WithCtrl),
            fixture => Type(fixture.Window, "x"),
            fixture => Keys(fixture.Window, Key.F3));

        Assert.Contains("Find: x", AllText(screens[^1]), StringComparison.Ordinal);
        Assert.Contains("1 of 1, wrapped", AllText(screens[^1]), StringComparison.Ordinal);
    }
}
