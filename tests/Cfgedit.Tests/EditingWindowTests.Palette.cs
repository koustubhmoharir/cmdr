using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// The command palette of the window: Ctrl+F1 opens it in the tree, the table and text mode, listing the commands of the mode; the command chosen
/// runs as its key does; Esc changes nothing; with an inline field open the palette does not open and the field keeps its text; and the hints row
/// shows the palette's key before the quit key. The palette is answered by <see cref="WatchPalette"/>, and <see cref="DialogWatch"/> fails a test
/// whose palette does not open.
/// </summary>
public sealed partial class EditingWindowTests
{
    // A list of two objects, for the table.
    private const string PaletteTable = "[{\"name\": \"web\", \"port\": 8080}, {\"name\": \"db\", \"port\": 5432}]";

    // The palette's dialog: the title is Commands. The dialog is a FilterListDialog, which is not public enough to name its command type here.
    private static bool IsPalette(View view) => view is Dialog<int?> dialog && dialog.Title == "Commands";

    // Watches for the palette; the action runs while it is open, and it is closed by the action (or by Finish).
    private static DialogWatch WatchPalette(IApplication app, Action<View> whileOpen) =>
        new(app, "the command palette", IsPalette, whileOpen, null);

    // The first row of the screen that contains the label, as text with its end trimmed and the dialog's frame glyphs removed (so that it ends with
    // the key text), or null when no row has it.
    private static string? PaletteRow(TerminalScreen screen, string label) =>
        Enumerable.Range(0, screen.Cells.Count).Select(screen.Text).FirstOrDefault(row => row.Contains(label, StringComparison.Ordinal))?.TrimEnd(' ', '│', '┃');

    // Types the text as the user does: each character is a key press, and the filter field takes it.
    private static void TypeFilter(IApplication app, string text)
    {
        foreach (char c in text)
        {
            app.Keyboard.RaiseKeyDownEvent(new Key(c));
        }
    }

    [Fact]
    public void Ctrl_F1_in_the_tree_opens_the_palette_titled_Commands_with_the_tree_commands()
    {
        OpenedFile file = Open("app.json", PathDocument);
        string? title = null;
        string? duplicateRow = null;
        string? quitRow = null;

        Run(file, 100, 40, null, null, (app, w) =>
        {
            using var palette = WatchPalette(app, top =>
            {
                title = ((Dialog<int?>)top).Title;
                TerminalScreen screen = TerminalHarness.Snapshot(app, top, 100, 40);
                duplicateRow = PaletteRow(screen, "Duplicate");
                quitRow = PaletteRow(screen, "Quit");
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.Equal("Commands", title);
        Assert.NotNull(duplicateRow);
        Assert.EndsWith(" d", duplicateRow, StringComparison.Ordinal);
        Assert.NotNull(quitRow);
        Assert.EndsWith("^Q", quitRow, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_in_the_table_opens_the_palette_with_the_table_commands()
    {
        OpenedFile file = Open("list.json", PaletteTable);
        string? addRow = null;
        string? backRow = null;

        Run(file, 100, 40, null, null, (app, w) =>
        {
            Keys(w, new Key('T'));
            using var palette = WatchPalette(app, top =>
            {
                TerminalScreen screen = TerminalHarness.Snapshot(app, top, 100, 40);
                addRow = PaletteRow(screen, "Add row after");
                backRow = PaletteRow(screen, "Back to tree");
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotNull(addRow);
        Assert.EndsWith(" a", addRow, StringComparison.Ordinal);
        Assert.NotNull(backRow);
        Assert.EndsWith("Esc", backRow, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_in_text_mode_opens_the_palette_with_the_text_commands()
    {
        OpenedFile file = Open("app.json", PathDocument);
        string? parseRow = null;
        string? treeRow = null;

        Run(file, 100, 40, null, null, (app, w) =>
        {
            Keys(w, Key.E.WithCtrl);
            using var palette = WatchPalette(app, top =>
            {
                TerminalScreen screen = TerminalHarness.Snapshot(app, top, 100, 40);
                parseRow = PaletteRow(screen, "Parse");
                treeRow = PaletteRow(screen, "Tree");
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotNull(parseRow);
        Assert.EndsWith("F5", parseRow, StringComparison.Ordinal);
        Assert.NotNull(treeRow);
        Assert.EndsWith("^E", treeRow, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_Text_mode_in_the_palette_switches_to_text_mode()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Session session = Run(file, 100, 24, null, null, (app, w) =>
        {
            using var palette = WatchPalette(app, _ =>
            {
                TypeFilter(app, "text mode");
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.Equal(EditMode.Text, session.Window.Controller.Mode);
    }

    [Fact]
    public void Choosing_Duplicate_in_the_palette_duplicates_the_node_as_d_does()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Session viaKey = Run(file, 100, 24, null, null, (_, w) => Keys(w, Key.CursorDown, new Key('d')));
        Session viaPalette = Run(file, 100, 24, null, null, (_, w) => Keys(w, Key.CursorDown), (app, w) =>
        {
            using var palette = WatchPalette(app, _ =>
            {
                TypeFilter(app, "duplicate");
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotEqual(Text(viaKey), PathDocument);
        Assert.Equal(Text(viaKey), Text(viaPalette));
    }

    [Fact]
    public void Esc_in_the_palette_changes_nothing()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Session session = Run(file, 100, 24, null, null, (app, w) =>
        {
            using var palette = WatchPalette(app, _ => app.Keyboard.RaiseKeyDownEvent(Key.Esc));
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.Equal(PathDocument, Text(session));
        Assert.Equal(EditMode.Tree, session.Window.Controller.Mode);
    }

    [Fact]
    public void Ctrl_F1_with_the_search_field_focused_moves_the_focus_to_the_tree_and_lists_the_tree_commands()
    {
        OpenedFile file = Open("app.json", PathDocument);
        string? addRow = null;
        bool treeFocusWhileOpen = false;

        Run(file, 100, 24, null, null, (_, w) => Keys(w, Key.CursorDown, new Key('/')), (_, w) => Type(w, "abc"), (app, w) =>
        {
            using var palette = WatchPalette(app, top =>
            {
                treeFocusWhileOpen = w.Tree.HasFocus;
                addRow = PaletteRow(TerminalHarness.Snapshot(app, top, 100, 24), "Add after");
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.True(treeFocusWhileOpen);
        Assert.NotNull(addRow);
    }

    [Fact]
    public void Choosing_Duplicate_from_the_palette_opened_in_the_search_field_duplicates_the_node_and_types_nothing_into_the_field()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Session viaKey = Run(file, 100, 24, null, null, (_, w) => Keys(w, Key.CursorDown, new Key('d')));
        Session viaPalette = Run(file, 100, 24, null, null, (_, w) => Keys(w, Key.CursorDown, new Key('/')), (_, w) => Type(w, "abc"), (app, w) =>
        {
            using var palette = WatchPalette(app, _ =>
            {
                TypeFilter(app, "duplicate");
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotEqual(Text(viaKey), PathDocument);
        Assert.Equal(Text(viaKey), Text(viaPalette));
        Assert.StartsWith("Find: abc", viaPalette.Screens[^1].Text(BarRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Esc_in_the_palette_opened_from_the_search_field_gives_the_focus_back_to_the_field()
    {
        OpenedFile file = Open("app.json", PathDocument);

        // The field takes the focus with its text selected, so End first leaves the caret at the end; then a typed character is the field's.
        Session session = Run(
            file,
            100,
            24,
            null,
            null,
            (_, w) => Keys(w, Key.CursorDown, new Key('/')),
            (_, w) => Type(w, "abc"),
            (app, w) =>
            {
                using var palette = WatchPalette(app, _ => app.Keyboard.RaiseKeyDownEvent(Key.Esc));
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            },
            (_, w) => Keys(w, Key.End),
            (_, w) => Type(w, "z"));

        Assert.Equal(PathDocument, Text(session));
        Assert.StartsWith("Find: abcz", session.Screens[^1].Text(BarRow), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_with_an_inline_field_open_opens_no_palette_and_the_field_keeps_its_text()
    {
        OpenedFile file = Open("app.json", PathDocument);
        string? fieldText = null;

        Session session = Run(file, 100, 24, null, null, (app, w) =>
        {
            // Down to the value of "a", then Enter opens its field.
            Keys(w, Key.CursorDown, Key.Enter);
            Type(w, "zz");
            fieldText = EditorOf(w).Text;
            using var palette = new DialogWatch(app, "no command palette", IsPalette, null, null);
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish(expectOpened: false);
            Assert.Equal(fieldText, EditorOf(w).Text);
        });

        Assert.False(string.IsNullOrEmpty(fieldText));
        Assert.DoesNotContain("Commands", session.Screens[^1].Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void The_palette_key_is_the_first_of_the_hints_right_part_in_the_tree_and_the_quit_key_stays_last()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Session session = Run(file, 100, 24, null, null);

        Assert.EndsWith("^F1 Commands  ^Q Quit", session.Screens[0].Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void While_an_inline_field_is_open_the_hints_right_part_is_the_quit_key_alone()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Session session = Run(file, 100, 24, null, null, (_, w) => Keys(w, Key.CursorDown, Key.Enter));

        string row = session.Screens[^1].Text(23);
        Assert.EndsWith("^Q Quit", row, StringComparison.Ordinal);
        Assert.DoesNotContain("^F1", row, StringComparison.Ordinal);
    }

    [Fact]
    public void The_hosted_hints_right_part_is_the_palette_key_then_Back_to_the_host()
    {
        OpenedFile file = OpenHosted(HostedDoc);

        Session session = RunHosted(file, 100, 24, null, null);

        Assert.EndsWith($"^F1 Commands  ^Q Back to {HostName}", session.Screens[0].Text(23), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_F1_in_the_hosted_tree_lists_Back_to_the_host_and_no_Open_file()
    {
        OpenedFile file = OpenHosted(HostedDoc);
        string? backRow = null;
        string? openRow = null;

        RunHosted(file, 100, 40, null, null, (app, w) =>
        {
            using var palette = WatchPalette(app, top =>
            {
                TerminalScreen screen = TerminalHarness.Snapshot(app, top, 100, 40);
                backRow = PaletteRow(screen, $"Back to {HostName}");
                openRow = PaletteRow(screen, "Open file");
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });
            w.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotNull(backRow);
        Assert.EndsWith("^Q", backRow, StringComparison.Ordinal);
        Assert.Null(openRow);
    }
}
