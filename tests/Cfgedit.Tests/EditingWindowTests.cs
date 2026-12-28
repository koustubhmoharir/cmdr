using System.Runtime.ExceptionServices;
using System.Text;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tests;

/// <summary>
/// Editing in the tree, as drawn: the inline field and where it sits, commit, cancel and errors, Tab walks, the multi-line editor, undo and
/// redo, save with its external-change check, quit and switch with the unsaved-changes prompt, and the message line. Keys go through the
/// window. Dialogs are answered by a watch whose timer runs inside the dialog's loop, and message expiry is driven by a fake timer.
/// </summary>
[Collection("Terminal GUI")]
public sealed partial class EditingWindowTests : IDisposable
{
    private const string JsonText = "{\n  \"name\": \"web\",\n  \"port\": 8080\n}";
    // The tree's hints at 80 columns, as far as the row shows them: the palette's key and the quit key take the right part, so the left part is cut
    // inside Tab Next, with the gap before the right part (see HintsAt80 in MainWindowTests).
    private const string TreeHints = "a/i Add  d Dup  t Type  / Find  c Copy  Alt+E Text  Tab N…";
    private const string EditingHints = "F4 Multi-line  Tab Next  Esc Cancel  Enter Commit";
    private const string SearchHints = "Alt+C Case  Alt+W Word  Alt+R Regex";
    private const string QuitHint = "^Q Quit";

    // The muted red of logvu's error labels, as TreeColors.Error.
    private static readonly Color ErrorColor = new(0xD7, 0x5F, 0x5F);

    private readonly List<string> _folders = [];

    // ----- Inline field -----

    [Fact]
    public void Enter_on_a_json_value_opens_the_field_over_the_value_and_runs_to_the_right_edge()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal("    name: web", Inside(screen, 1));
        Assert.Equal("w", screen.Cells[1][10].Grapheme);
        Assert.Equal(" ", screen.Cells[1][9].Grapheme);
        AssertHints(screen, EditingHints);
    }

    [Fact]
    public void Enter_on_an_empty_value_opens_a_field_at_the_minimum_width()
    {
        OpenedFile file = Open("settings.json", "{\n  \"name\": \"\"\n}");

        Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Assert.Equal(10, EditorOf(w).Frame.Width));
    }

    [Fact]
    public void Enter_on_a_value_opens_a_field_two_columns_wider_than_its_text()
    {
        OpenedFile file = Open("settings.json", "{\n  \"name\": \"hello world\"\n}");

        Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Assert.Equal(13, EditorOf(w).Frame.Width));
    }

    [Fact]
    public void A_value_longer_than_the_space_to_the_right_edge_gives_a_field_that_ends_at_the_right_edge()
    {
        OpenedFile file = Open("settings.json", "{\n  \"name\": \"" + new string('x', 70) + "\"\n}");

        Run(
            file,
            40,
            12,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) =>
            {
                InlineEditor editor = EditorOf(w);
                Assert.Equal(w.Tree.Viewport.Width, editor.Frame.X + editor.Frame.Width);
            });
    }

    [Fact]
    public void Typing_widens_the_field_and_deleting_narrows_it_to_no_less_than_the_minimum()
    {
        OpenedFile file = Open("settings.json", "{\n  \"name\": \"\"\n}");

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Type(w, new string('a', 15)),
            (_, w) => Assert.Equal(17, EditorOf(w).Frame.Width),
            (_, w) => Keys(w, Enumerable.Repeat(Key.Backspace, 3).ToArray()),
            (_, w) => Assert.Equal(14, EditorOf(w).Frame.Width),
            (_, w) => Keys(w, Enumerable.Repeat(Key.Backspace, 12).ToArray()),
            (_, w) => Assert.Equal(InlineEditor.MinWidth, EditorOf(w).Frame.Width));

        // The field widens before it would scroll, so every typed character stays on screen, not only the last ones.
        TerminalScreen typed = session.Screens[2];
        Assert.StartsWith("    name: " + new string('a', 15), typed.Text(1), StringComparison.Ordinal);
    }

    [Fact]
    public void A_short_wide_value_gives_the_minimum_width()
    {
        OpenedFile file = Open("settings.json", "{\n  \"name\": \"日本\"\n}");

        Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Assert.Equal(10, EditorOf(w).Frame.Width));
    }

    [Fact]
    public void A_long_wide_value_counts_two_columns_per_character()
    {
        OpenedFile file = Open("settings.json", "{\n  \"name\": \"日本語日本語\"\n}");

        Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Assert.Equal(14, EditorOf(w).Frame.Width));
    }

    [Fact]
    public void Enter_on_a_json_key_opens_the_field_over_the_key()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.CursorDown, Key.Enter));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal("n", screen.Cells[1][4].Grapheme);
        Assert.Equal("    name", Inside(screen, 1));
    }

    [Fact]
    public void Enter_on_an_attribute_value_on_a_wrapped_continuation_line_opens_the_field_on_that_line()
    {
        string text = "<configuration>\n  <add key=\"a\" note=\"" + new string('b', 22) + "\"/>\n</configuration>";
        OpenedFile file = Open("app.config", text);

        Session session = Run(
            file,
            40,
            12,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.CursorRight, Key.CursorRight, Key.CursorRight, Key.Enter));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal(new string(' ', 9) + "note=\"" + new string('b', 22) + "  \"", Inside(screen, 2));
        Assert.Contains("/> (0)", Inside(screen, 3));
        Assert.Equal("=", screen.Cells[2][13].Grapheme);
        Assert.Equal("b", screen.Cells[2][15].Grapheme);
    }

    [Fact]
    public void Enter_on_the_text_of_a_text_only_element_opens_the_field_over_the_text()
    {
        OpenedFile file = Open("app.config", "<configuration>\n  <note>hello</note>\n</configuration>");

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal("h", screen.Cells[1][10].Grapheme);
        // The closing tag follows the field's reserved width.
        Assert.Equal("    <note>hello     </note>", Inside(screen, 1));
    }

    [Fact]
    public void Empty_xml_attribute_grows_and_cancel_restores_the_row()
    {
        const string source = "<a x=\"\" y=\"z\">text</a>";
        OpenedFile file = Open("app.config", source);
        Session session = Run(file, 40, 12, null,
            (_, w) => Keys(w, Key.CursorRight, Key.CursorRight),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Type(w, "abcdefghijklmnop"),
            (_, w) => Keys(w, Key.Esc));
        Assert.Contains("y=\"z\"", string.Join("", Enumerable.Range(0, 5).Select(y => Inside(session.Screens[2], y))));
        Assert.Contains("x=\" \" y=\"z\">text</a>", Inside(session.Screens[^1], 0));
    }

    [Fact]
    public void Typing_and_Enter_changes_the_document_and_the_cursor_stays_on_the_part()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace),
            (_, w) => Type(w, "gateway"),
            (_, w) => Keys(w, Key.Enter));

        Assert.Equal("{\n  \"name\": \"gateway\",\n  \"port\": 8080\n}", Text(session));
        Assert.Equal(1, session.Window.Tree.CursorRow);
        Assert.Equal(1, session.Window.Tree.CursorPart);
        Assert.Equal("    name: gateway", Inside(session.Screens[^1], 1));
        Assert.Equal("$.name  string", Head(session.Screens[^1].Text(22), "$.name  string"));
    }

    [Fact]
    public void Esc_cancels_the_field_and_leaves_the_document_as_it_was()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Type(w, "xyz"),
            (_, w) => Keys(w, Key.Esc));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal(JsonText, Text(session));
        Assert.Equal("    name: web", Inside(screen, 1));
        Assert.Contains("[jsonc]", screen.Text(22), StringComparison.Ordinal);
        AssertHints(screen, TreeHints);
    }

    [Fact]
    public void Committing_unchanged_text_is_a_no_op_with_no_undo_entry()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.Enter),
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Equal(JsonText, Text(session));
        Assert.Equal("Nothing to undo", Head(session.Screens[^1].Text(22), "Nothing to undo"));
    }

    [Fact]
    public void An_error_keeps_the_field_open_with_the_typed_text_and_shows_the_message()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End),
            (_, w) => Type(w, "x"),
            (_, w) => Keys(w, Key.Enter));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal(JsonText, Text(session));
        Assert.Equal("'8080x' is not a valid number", Head(screen.Text(22), "'8080x' is not a valid number"));
        Assert.Equal("8", screen.Cells[2][10].Grapheme);
        AssertHints(screen, EditingHints);
    }

    [Fact]
    public void A_duplicate_key_keeps_the_field_open_and_shows_the_message()
    {
        OpenedFile file = Open("settings.json", "{\"a\": 1, \"b\": 2}");

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.Enter),
            (_, w) => Keys(w, Key.Backspace),
            (_, w) => Type(w, "a"),
            (_, w) => Keys(w, Key.Enter));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal("{\"a\": 1, \"b\": 2}", Text(session));
        Assert.Equal("a member named 'a' already exists", Head(screen.Text(22), "a member named 'a' already exists"));
        Assert.Equal("    a", Inside(screen, 2));
    }

    // ----- Tab and Shift+Tab -----

    [Fact]
    public void Tab_commits_and_opens_the_next_editable_part_and_Shift_Tab_goes_back()
    {
        OpenedFile file = Open("settings.json", "{\n  \"a\": \"x\",\n  \"b\": \"y\",\n  \"c\": \"z\"\n}");

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End),
            (_, w) => Type(w, "1"),
            (_, w) => Keys(w, Key.Tab),
            (_, w) => Keys(w, Key.End),
            (_, w) => Type(w, "2"),
            (_, w) => Keys(w, Key.Tab.WithShift));

        Assert.Equal("{\n  \"a\": \"x1\",\n  \"b2\": \"y\",\n  \"c\": \"z\"\n}", Text(session));
        Assert.Equal(1, session.Window.Tree.CursorRow);
        Assert.Equal(1, session.Window.Tree.CursorPart);
        Assert.Equal("    a: x1", Inside(session.Screens[^1], 1));
    }

    [Fact]
    public void Tab_skips_a_part_that_has_no_editor()
    {
        OpenedFile file = Open("settings.json", "{\n  \"b\": \"a\\rb\",\n  \"c\": \"z\"\n}");

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.Enter),
            (_, w) => Keys(w, Key.Tab));

        Assert.Equal(2, session.Window.Tree.CursorRow);
        Assert.Equal(0, session.Window.Tree.CursorPart);
        Assert.Equal("    c", Inside(session.Screens[^1], 2));
    }

    [Fact]
    public void Tab_in_the_tree_moves_the_cursor_without_opening_an_editor()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.Tab));

        Assert.Equal(1, session.Window.Tree.CursorRow);
        Assert.Equal(0, session.Window.Tree.CursorPart);
        Assert.Equal("    name: web", Inside(session.Screens[^1], 1));
    }

    // ----- Flip, null, no editor -----

    [Fact]
    public void Enter_on_a_json_boolean_opens_the_type_menu_with_its_type_chosen_and_never_flips_it()
    {
        OpenedFile file = Open("settings.json", "{\n  \"on\": true\n}");
        int? preselected = null;

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the type menu",
                    v => v is ChoiceDialog,
                    v =>
                    {
                        preselected = ((ChoiceDialog)v).List.SelectedItem;
                        PickItem(3)(v);
                    },
                    null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter);
                dialog.Finish();
            });

        Assert.Equal(2, preselected);
        Assert.Equal("{\n  \"on\": false\n}", Text(session));
    }

    [Fact]
    public void F2_on_a_json_null_opens_the_type_menu_with_null_chosen_and_a_choice_commits_it()
    {
        OpenedFile file = Open("settings.json", "{\n  \"none\": null\n}");
        int? preselected = null;

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the type menu",
                    v => v is ChoiceDialog,
                    v =>
                    {
                        preselected = ((ChoiceDialog)v).List.SelectedItem;
                        PickItem(0)(v);
                    },
                    null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.F2);
                dialog.Finish();
            });

        Assert.Equal(4, preselected);
        Assert.Equal("{\n  \"none\": \"null\"\n}", Text(session));
    }

    [Fact]
    public void Esc_in_the_type_menu_changes_nothing_and_adds_no_undo_entry()
    {
        const string text = "{\n  \"on\": true\n}";
        OpenedFile file = Open("settings.json", text);

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "the type menu", v => v is ChoiceDialog, v => v.NewKeyDownEvent(Key.Esc), null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter);
                dialog.Finish();
            },
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Equal(text, Text(session));
        Assert.Equal("Nothing to undo", Head(session.Screens[^1].Text(22), "Nothing to undo"));
    }

    [Fact]
    public void Choosing_the_current_type_in_the_menu_is_a_no_op_with_no_undo_entry()
    {
        const string text = "{\n  \"on\": true\n}";
        OpenedFile file = Open("settings.json", text);

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "the type menu", v => v is ChoiceDialog, PickItem(2), null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter);
                dialog.Finish();
            },
            (_, w) => Keys(w, Key.Z.WithCtrl));

        Assert.Equal(text, Text(session));
        Assert.Equal("Nothing to undo", Head(session.Screens[^1].Text(22), "Nothing to undo"));
    }

    [Fact]
    public void Enter_on_a_value_with_a_lone_carriage_return_says_it_can_only_be_edited_in_text_mode()
    {
        OpenedFile file = Open("settings.json", "{\n  \"cr\": \"a\\rb\"\n}");

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter));

        Assert.Equal("{\n  \"cr\": \"a\\rb\"\n}", Text(session));
        Assert.Equal("this value can only be edited in text mode (Alt+E)", Head(session.Screens[^1].Text(22), "this value can only be edited in text mode (Alt+E)"));
    }

    [Fact]
    public void Enter_on_the_summary_of_a_container_says_the_part_cannot_be_edited()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.Enter));

        Assert.Equal("this part cannot be edited", Head(session.Screens[^1].Text(22), "this part cannot be edited"));
    }

    [Fact]
    public void F2_on_the_summary_of_a_container_says_the_part_cannot_be_edited()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.F2));

        Assert.Equal("this part cannot be edited", Head(session.Screens[^1].Text(22), "this part cannot be edited"));
    }

    // ----- Multi-line editor -----

    [Fact]
    public void F4_in_the_field_opens_the_multi_line_editor_and_OK_commits_its_text()
    {
        OpenedFile file = Open("settings.json", JsonText);
        TerminalScreen? shown = null;

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        shown = Snap(app, v, 80, 24);
                        ((MultilineEditor)v).Area.Text = "a\nb";
                    },
                    "OK");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.F4);
                dialog.Finish();
            });

        Assert.NotNull(shown);
        Assert.Contains("Edit string $.name", shown!.Text(0), StringComparison.Ordinal);
        Assert.Equal("{\n  \"name\": \"a\\nb\",\n  \"port\": 8080\n}", Text(session));
        Assert.Equal("$.name  string", Head(session.Screens[^1].Text(22), "$.name  string"));
    }

    [Fact]
    public void A_multi_line_value_shows_every_line_above_the_buttons_at_80_by_24()
    {
        OpenedFile file = Open("settings.json", "{\n  \"text\": \"l1\\nl2\\nl3\\nl4\\nl5\"\n}");

        TerminalScreen shown = OpenMultiLine(file, 80, 24);

        AssertEveryLineVisible(shown);
    }

    [Fact]
    public void A_multi_line_value_shows_every_line_above_the_buttons_at_40_by_12()
    {
        OpenedFile file = Open("settings.json", "{\n  \"text\": \"l1\\nl2\\nl3\\nl4\\nl5\"\n}");

        TerminalScreen shown = OpenMultiLine(file, 40, 12);

        AssertEveryLineVisible(shown);
    }

    [Theory]
    [InlineData(80, 24)]
    [InlineData(40, 12)]
    public void A_multi_line_value_that_fails_to_apply_keeps_the_dialog_open_and_shows_the_error_above_the_buttons(int width, int height)
    {
        OpenedFile file = Open("settings.json", JsonText);
        TerminalScreen? shown = null;
        bool stillOpen = false;

        Session session = Run(
            file,
            width,
            height,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        var editor = (MultilineEditor)v;
                        editor.Area.Text = "80x";
                        editor.NewKeyDownEvent(Key.Enter.WithCtrl);
                        stillOpen = app.TopRunnableView is MultilineEditor;
                        shown = Snap(app, v, width, height);
                    },
                    "Cancel");
                Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });

        Assert.True(stillOpen, "the dialog closed on the error");
        Assert.NotNull(shown);
        int label = shown!.RowOf("'80x' is not a valid number");
        Assert.True(label < shown.RowOf("OK"), Drawn(shown));
        Assert.True(label < shown.RowOf("Cancel"), Drawn(shown));
        Assert.Equal(JsonText, Text(session));
    }

    [Fact]
    public void F2_in_the_multi_line_editor_commits_the_text()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        ((MultilineEditor)v).Area.Text = "a\nb";
                        v.NewKeyDownEvent(Key.F2);
                    },
                    button: null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });

        Assert.Equal("{\n  \"name\": \"a\\nb\",\n  \"port\": 8080\n}", Text(session));
    }

    [Fact]
    public void Esc_in_the_multi_line_editor_cancels_and_leaves_the_value()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        ((MultilineEditor)v).Area.Text = "a\nb";
                        v.NewKeyDownEvent(Key.Esc);
                    },
                    button: null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });

        Assert.Equal(JsonText, Text(session));
    }

    [Fact]
    public void Ctrl_Enter_with_the_text_area_focused_commits_the_text()
    {
        Session session = PressInMultiLine(Key.Enter.WithCtrl);

        Assert.Equal("{\n  \"name\": \"a\\nb\",\n  \"port\": 8080\n}", Text(session));
    }

    [Fact]
    public void F2_with_the_text_area_focused_commits_the_text()
    {
        Session session = PressInMultiLine(Key.F2);

        Assert.Equal("{\n  \"name\": \"a\\nb\",\n  \"port\": 8080\n}", Text(session));
    }

    [Fact]
    public void Esc_with_the_text_area_focused_cancels_and_leaves_the_value()
    {
        Session session = PressInMultiLine(Key.Esc);

        Assert.Equal(JsonText, Text(session));
    }

    [Fact]
    public void Enter_in_the_multi_line_editor_adds_a_line_feed_and_does_not_commit()
    {
        OpenedFile file = Open("settings.json", JsonText);
        string? typed = null;

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        var editor = (MultilineEditor)v;
                        editor.Area.Text = "a";
                        editor.Area.CaretOffset = 1;
                        editor.Area.SetFocus();
                        app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                        typed = editor.Area.Text;
                    },
                    "Cancel");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });

        Assert.Equal("a\n", typed);
        Assert.Equal(JsonText, Text(session));
    }

    [Fact]
    public void Tab_in_the_multi_line_editor_moves_the_focus_to_the_buttons_and_adds_no_tab()
    {
        OpenedFile file = Open("settings.json", JsonText);
        bool areaFocused = true;
        bool buttonFocused = false;
        string? text = null;

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        var editor = (MultilineEditor)v;
                        editor.Area.Text = "a";
                        editor.Area.SetFocus();
                        app.Keyboard.RaiseKeyDownEvent(Key.Tab);
                        areaFocused = editor.Area.HasFocus;
                        buttonFocused = ButtonsOf(v).Any(button => button.HasFocus);
                        text = editor.Area.Text;
                    },
                    "Cancel");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });

        Assert.False(areaFocused);
        Assert.True(buttonFocused);
        Assert.Equal("a", text);
        Assert.Equal(JsonText, Text(session));
    }

    /// <summary>
    /// Opens the multi-line editor on the name, sets its text to "a" and "b" on two lines, focuses the text area, and presses the key
    /// through the application, so that the key reaches the focused view first. The key itself must close the editor.
    /// </summary>
    private Session PressInMultiLine(Key key)
    {
        OpenedFile file = Open("settings.json", JsonText);

        return Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(
                    app,
                    "the multi-line editor",
                    v => v is MultilineEditor,
                    v =>
                    {
                        var editor = (MultilineEditor)v;
                        editor.Area.Text = "a\nb";
                        editor.Area.SetFocus();
                        app.Keyboard.RaiseKeyDownEvent(key);
                    },
                    button: null);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });
    }

    // ----- Undo and redo -----

    [Fact]
    public void Ctrl_Z_undoes_the_edit_and_puts_the_focus_back_on_its_node_and_Ctrl_Y_redoes_it()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace),
            (_, w) => Type(w, "9999"),
            (_, w) => Keys(w, Key.Enter, Key.CursorUp, Key.Z.WithCtrl),
            (_, w) => Keys(w, Key.Y.WithCtrl));

        Assert.Equal("$.port  number", Head(session.Screens[3].Text(22), "$.port  number"));
        Assert.Equal("{\n  \"name\": \"web\",\n  \"port\": 9999\n}", Text(session));
        Assert.Equal(2, session.Window.Tree.CursorRow);
    }

    [Fact]
    public void The_u_key_undoes_and_Ctrl_Y_redoes()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace),
            (_, w) => Type(w, "gw"),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, new Key('u')),
            (_, w) => Keys(w, Key.Y.WithCtrl));

        Assert.Equal("{\n  \"name\": \"gw\",\n  \"port\": 8080\n}", Text(session));
    }

    [Fact]
    public void Ctrl_R_does_not_redo()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace, Key.Backspace),
            (_, w) => Type(w, "gw"),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, new Key('u')),
            (_, w) => Keys(w, Key.R.WithCtrl));

        Assert.Equal("{\n  \"name\": \"web\",\n  \"port\": 8080\n}", Text(session));
    }

    [Fact]
    public void Redo_with_nothing_undone_says_so()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.Y.WithCtrl));

        Assert.Equal("Nothing to redo", Head(session.Screens[^1].Text(22), "Nothing to redo"));
    }

    // ----- Save -----

    [Fact]
    public void Ctrl_S_on_a_clean_document_shows_Saved_and_keeps_the_title_without_a_marker()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = RunNested(file, 80, 24, null, (_, w) => Keys(w, Key.S.WithCtrl));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal("Saved", Head(screen.Text(22), "Saved"));
        Assert.Contains("settings.json ▾ [jsonc]", screen.Text(0), StringComparison.Ordinal);
        Assert.Equal(JsonText, File.ReadAllText(file.Path));
    }

    [Fact]
    public void Ctrl_S_after_an_edit_saves_shows_Saved_and_clears_the_title_marker()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace),
            (_, w) => Type(w, "gw"),
            (_, w) => Keys(w, Key.Enter, Key.S.WithCtrl));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal("Saved", Head(screen.Text(22), "Saved"));
        Assert.Contains("settings.json ▾ [jsonc]", screen.Text(0), StringComparison.Ordinal);
        Assert.Equal("{\n  \"name\": \"gw\",\n  \"port\": 8080\n}", File.ReadAllText(file.Path));
        Assert.Equal(Shared.Tui.BarColors.Text, screen.At("Saved").Foreground);
    }

    [Fact]
    public void The_title_has_a_star_while_the_document_differs_from_the_file()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace),
            (_, w) => Type(w, "gw"),
            (_, w) => Keys(w, Key.Enter),
            (_, w) => Keys(w, Key.Z.WithCtrl),
            (_, w) => Keys(w, Key.S.WithCtrl));

        Assert.Contains("settings.json* ▾ [jsonc]", session.Screens[3].Text(0), StringComparison.Ordinal);
        Assert.Contains("settings.json ▾ [jsonc]", session.Screens[4].Text(0), StringComparison.Ordinal);
        Assert.Contains("settings.json ▾ [jsonc]", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_S_while_the_field_is_open_commits_the_field_first()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End),
            (_, w) => Type(w, "!"),
            (_, w) => Keys(w, Key.S.WithCtrl));

        Assert.Equal("{\n  \"name\": \"web!\",\n  \"port\": 8080\n}", File.ReadAllText(file.Path));
        Assert.Equal("Saved", Head(session.Screens[^1].Text(22), "Saved"));
    }

    [Fact]
    public void Saving_over_a_file_changed_on_disk_asks_and_Overwrite_writes_the_document()
    {
        OpenedFile file = Open("settings.json", JsonText);
        File.WriteAllText(file.Path, "{\"changed\": true}");

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the save prompt", IsDialogTitled("Save"), null, "Overwrite");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "gw");
                Keys(w, Key.Enter, Key.S.WithCtrl);
                prompt.Finish();
            });

        Assert.Equal("{\n  \"name\": \"gw\",\n  \"port\": 8080\n}", File.ReadAllText(file.Path));
        Assert.Equal("Saved", Head(session.Screens[^1].Text(22), "Saved"));
    }

    [Fact]
    public void Reload_on_a_changed_file_asks_again_and_then_replaces_the_document_with_the_file()
    {
        OpenedFile file = Open("settings.json", JsonText);
        File.WriteAllText(file.Path, "{\"changed\": true}");

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var save = new DialogWatch(app, "the save prompt", IsDialogTitled("Save"), null, "Reload");
                using var reload = new DialogWatch(app, "the reload prompt", IsDialogTitled("Reload"), null, "Reload");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "gw");
                Keys(w, Key.Enter, Key.S.WithCtrl);
                save.Finish();
                reload.Finish();
            });

        Assert.Equal("{\"changed\": true}", Text(session));
        Assert.Equal("{\"changed\": true}", File.ReadAllText(file.Path));
        Assert.Equal("Reloaded", Head(session.Screens[^1].Text(22), "Reloaded"));
        Assert.Contains("[jsonc]", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void Cancelling_the_reload_confirmation_keeps_the_document_and_the_file()
    {
        OpenedFile file = Open("settings.json", JsonText);
        File.WriteAllText(file.Path, "{\"changed\": true}");

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var save = new DialogWatch(app, "the save prompt", IsDialogTitled("Save"), null, "Reload");
                using var reload = new DialogWatch(app, "the reload prompt", IsDialogTitled("Reload"), null, "Cancel");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "gw");
                Keys(w, Key.Enter, Key.S.WithCtrl);
                save.Finish();
                reload.Finish();
            });

        Assert.Equal("{\"changed\": true}", File.ReadAllText(file.Path));
        Assert.Contains("\"gw\"", Text(session), StringComparison.Ordinal);
        Assert.Contains("settings.json* ▾ [jsonc]", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Cancelling_the_external_change_prompt_writes_nothing()
    {
        OpenedFile file = Open("settings.json", JsonText);
        File.WriteAllText(file.Path, "{\"changed\": true}");

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the save prompt", IsDialogTitled("Save"), null, "Cancel");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "gw");
                Keys(w, Key.Enter, Key.S.WithCtrl);
                prompt.Finish();
            });

        Assert.Equal("{\"changed\": true}", File.ReadAllText(file.Path));
        Assert.Contains("settings.json* ▾ [jsonc]", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void A_save_that_fails_shows_the_error_in_the_error_colour_and_keeps_the_window_open()
    {
        OpenedFile file = Open("settings.json", JsonText);
        string folder = Path.GetDirectoryName(file.Path)!;

        Session session = Run(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                Directory.Delete(folder, recursive: true);
                using var prompt = new DialogWatch(app, "the save prompt", IsDialogTitled("Save"), null, "Overwrite");
                Keys(w, Key.S.WithCtrl);
                prompt.Finish();
            });

        TerminalScreen screen = session.Screens[^1];
        Assert.Contains("does not exist", screen.Text(22), StringComparison.Ordinal);
        Assert.Equal(Shared.Tui.StatusColors.Error, screen.At("does not exist").Foreground);
        Assert.False(session.Window.Stopped);
    }

    // ----- Quit and switch -----

    [Fact]
    public void Ctrl_Q_on_a_clean_document_stops_without_a_prompt()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "no prompt", IsDialogTitled("Quit"), null, "Cancel");
                Keys(w, Key.Q.WithCtrl);
                prompt.Finish(expectOpened: false);
            });

        Assert.True(session.Window.Stopped);
    }

    [Theory]
    [InlineData("Cancel", false, false)]
    [InlineData("Discard", true, false)]
    [InlineData("Save", true, true)]
    public void Ctrl_Q_with_unsaved_changes_asks_and_each_answer_is_applied(string answer, bool stopped, bool saved)
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                using var prompt = new DialogWatch(app, "the quit prompt", IsDialogTitled("Quit"), null, answer);
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "gw");
                Keys(w, Key.Enter, Key.Q.WithCtrl);
                prompt.Finish();
            });

        Assert.Equal(stopped, session.Window.Stopped);
        string expected = saved ? "{\n  \"name\": \"gw\",\n  \"port\": 8080\n}" : JsonText;
        Assert.Equal(expected, File.ReadAllText(file.Path));
    }

    [Fact]
    public void Ctrl_Q_with_a_failing_save_keeps_the_window_open_with_the_error()
    {
        OpenedFile file = Open("settings.json", JsonText);
        string folder = Path.GetDirectoryName(file.Path)!;

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (app, w) =>
            {
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End, Key.Backspace, Key.Backspace, Key.Backspace);
                Type(w, "gw");
                Keys(w, Key.Enter);
                Directory.Delete(folder, recursive: true);
                using var quit = new DialogWatch(app, "the quit prompt", IsDialogTitled("Quit"), null, "Save");
                using var save = new DialogWatch(app, "the save prompt", IsDialogTitled("Save"), null, "Overwrite");
                Keys(w, Key.Q.WithCtrl);
                quit.Finish();
                save.Finish();
            });

        Assert.False(session.Window.Stopped);
        Assert.Contains("does not exist", session.Screens[^1].Text(22), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_O_in_a_tab_asks_the_host_to_browse_and_keeps_the_document()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.O.WithCtrl));

        var host = (FakeEditorHost)session.Window.EditorHost!;
        Assert.Equal(1, host.BrowseCount);
        Assert.Equal(0, host.QuitCount);
        Assert.Equal("$  object", Head(session.Screens[^1].Text(22), "$  object"));
    }

    [Fact]
    public void Ctrl_O_nested_does_nothing_and_keeps_the_field_open()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = RunNested(
            file,
            80,
            24,
            null,
            (_, w) => Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter),
            (_, w) => Keys(w, Key.O.WithCtrl));

        Assert.True(session.Window.Tree.IsEditing);
        Assert.False(session.Window.Stopped);
    }

    // ----- Messages -----

    [Fact]
    public void Any_key_clears_a_message_and_the_detail_line_comes_back()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.Z.WithCtrl), (_, w) => Keys(w, Key.CursorDown));

        Assert.Equal("Nothing to undo", Head(session.Screens[1].Text(22), "Nothing to undo"));
        Assert.Equal("$.name  key", Head(session.Screens[2].Text(22), "$.name  key"));
    }

    [Fact]
    public void A_message_expires_after_four_seconds_and_restores_the_detail_line_and_the_hints()
    {
        OpenedFile file = Open("settings.json", JsonText);
        var expiries = new List<Action>();

        Session session = Run(
            file,
            80,
            24,
            (delay, expire) =>
            {
                Assert.Equal(TimeSpan.FromSeconds(4), delay);
                expiries.Add(expire);
                return () => { };
            },
            (_, w) => Keys(w, Key.Z.WithCtrl),
            (_, _) => expiries[^1]());

        Assert.Equal("Nothing to undo", Head(session.Screens[1].Text(22), "Nothing to undo"));
        Assert.Equal("$  object", Head(session.Screens[2].Text(22), "$  object"));
        AssertHints(session.Screens[2], TreeHints);
    }

    [Fact]
    public void An_expired_message_while_the_field_is_open_brings_back_the_editing_hints()
    {
        OpenedFile file = Open("settings.json", JsonText);
        var expiries = new List<Action>();

        Session session = Run(
            file,
            80,
            24,
            (_, expire) =>
            {
                expiries.Add(expire);
                return () => { };
            },
            (_, w) => Keys(w, Key.CursorDown, Key.CursorDown, Key.CursorRight, Key.Enter, Key.End),
            (_, w) => Type(w, "x"),
            (_, w) => Keys(w, Key.Enter),
            (_, _) => expiries[^1]());

        Assert.Equal("$.port  number", Head(session.Screens[^1].Text(22), "$.port  number"));
        AssertHints(session.Screens[^1], EditingHints);
    }

    [Fact]
    public void An_information_message_is_drawn_in_the_normal_colour()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null, (_, w) => Keys(w, Key.Z.WithCtrl));

        TerminalScreen screen = session.Screens[^1];
        Assert.Equal(Shared.Tui.BarColors.Text, screen.At("Nothing to undo").Foreground);
    }

    [Fact]
    public void The_hints_name_the_tree_keys_and_the_quit_key_at_the_right_edge()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 80, 24, null);

        AssertHints(session.Screens[0], TreeHints);
    }

    [Fact]
    public void At_40_by_12_the_quit_key_stays_on_the_hints_row()
    {
        OpenedFile file = Open("settings.json", JsonText);

        Session session = Run(file, 40, 12, null);

        string row = session.Screens[0].Text(11);
        Assert.Equal("a/i Add  d Dup  t…  ^P Commands  ^Q Quit", row);
    }

    // ----- Helpers -----

    private static TerminalScreen Snap(IApplication app, View dialog, int width, int height) =>
        TerminalHarness.Snapshot(app, dialog, width, height);

    private static void AssertEveryLineVisible(TerminalScreen shown)
    {
        string drawn = Drawn(shown);
        Assert.Contains("Edit string $.text", shown.Text(0), StringComparison.Ordinal);
        int previous = -1;
        for (int i = 1; i <= 5; i++)
        {
            int row = shown.RowOf("l" + i);
            Assert.True(row > previous, $"line l{i} is not below the one above it:\n{drawn}");
            previous = row;
        }

        Assert.True(shown.RowOf("Cancel") > previous, $"Cancel is drawn above the last line:\n{drawn}");
        Assert.True(shown.RowOf("OK") > previous, $"OK is drawn above the last line:\n{drawn}");
    }

    private static string Drawn(TerminalScreen screen) => string.Join("\n", Enumerable.Range(0, screen.Cells.Count).Select(screen.Text));

    /// <summary>
    /// The kind row of the Add dialog: the "Kind:" label, the kind and the ▾ of the drop-down on one row. The ▾ is looked for on that row
    /// only, since the window's own title row shows one too.
    /// </summary>
    private static void AssertKindRow(TerminalScreen screen, string kind)
    {
        string row = screen.Text(screen.RowOf("Kind:"));
        Assert.Contains(kind, row, StringComparison.Ordinal);
        Assert.Contains("▾", row, StringComparison.Ordinal);
    }

    private TerminalScreen OpenMultiLine(OpenedFile file, int width, int height)
    {
        TerminalScreen? shown = null;
        Run(
            file,
            width,
            height,
            null,
            (app, w) =>
            {
                using var dialog = new DialogWatch(app, "the multi-line editor", v => v is MultilineEditor, v => shown = Snap(app, v, width, height), "OK");
                Keys(w, Key.CursorDown, Key.CursorRight, Key.Enter.WithCtrl);
                dialog.Finish();
            });
        return shown ?? throw new InvalidOperationException("The multi-line editor was not shown.");
    }

    /// <summary>A row of the tree as drawn: the cells of the whole row (the tree has no border, so it starts at the first column), trailing spaces trimmed.</summary>
    private static string Inside(TerminalScreen screen, int row) =>
        string.Concat(screen.Cells[row].Select(cell => cell.Grapheme)).TrimEnd();

    // The first columns of a detail line, as long as the expected text. The info at the right edge follows the message, so the row is
    // compared only up to the expected text's length.
    private static string Head(string row, string expected) => row.Length > expected.Length ? row[..expected.Length] : row;

    // The inline field the tree holds while a value is edited.
    private static InlineEditor EditorOf(MainWindow window) => window.Tree.GetSubViews().OfType<InlineEditor>().Single();

    // Nested, the quit key is Back to the host, so the left part of the hints is cut sooner: its first columns and that key are compared.
    private static void AssertNestedHints(TerminalScreen screen, string left)
    {
        string row = screen.Text(23);
        Assert.StartsWith(left[..Math.Min(left.Length, 30)], row, StringComparison.Ordinal);
        Assert.EndsWith("^Q Back to cmdr", row, StringComparison.Ordinal);
    }

    private static void AssertHints(TerminalScreen screen, string left)
    {
        string row = screen.Text(23);
        Assert.StartsWith(left, row, StringComparison.Ordinal);
        Assert.EndsWith(QuitHint, row, StringComparison.Ordinal);
    }

    private static string Text(Session session) => Encoding.UTF8.GetString(session.Window.Tree.Document!.Source.Encode());

    private static Func<View, bool> IsDialogTitled(string title) => view => view is Dialog<int> dialog && dialog.Title == title;

    private static void Keys(MainWindow window, params Key[] keys)
    {
        foreach (Key key in keys)
        {
            window.NewKeyDownEvent(key);
        }
    }

    private static void Type(MainWindow window, string text)
    {
        foreach (char c in text)
        {
            window.NewKeyDownEvent(new Key(c));
        }
    }

    /// <summary>
    /// Runs the window in a tab of a host, with a fake host whose Quit stops it. The title bar is not drawn: the tree starts at the first row, and
    /// the detail line's right part has the window's information.
    /// </summary>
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

    /// <summary>
    /// Runs the window nested in a host, as <see cref="HostedEditor"/> shows it: the title bar is on the first row, and Ctrl+Q goes back to the
    /// host. The schema is the window's own, as the settings give it.
    /// </summary>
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

    private sealed record Session(List<TerminalScreen> Screens, MainWindow Window);

    private static IEnumerable<Button> ButtonsOf(View view) => view switch
    {
        Dialog<bool> dialog => dialog.Buttons,
        Dialog<int> dialog => dialog.Buttons,
        _ => [],
    };

    /// <summary>
    /// Watches for a dialog that <paramref name="matches"/>. The watch runs inside the dialog's loop (its timer fires there): it runs
    /// <paramref name="whileOpen"/> on the UI thread, then presses the button labelled <paramref name="button"/> when one is given (a
    /// dialog that the action closes itself needs none). <see cref="Finish"/>
    /// rethrows what the watch failed with, and asserts that the dialog opened, or with <c>expectOpened: false</c>, that it did not.
    /// </summary>
    private sealed class DialogWatch : IDisposable
    {
        private readonly IApplication _app;
        private readonly object? _timer;
        private readonly string _waitingFor;
        private ExceptionDispatchInfo? _failure;

        public DialogWatch(IApplication app, string waitingFor, Func<View, bool> matches, Action<View>? whileOpen, string? button)
        {
            _app = app;
            _waitingFor = waitingFor;
            _timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                if (Opened || app.TopRunnableView is not { } top || !matches(top))
                {
                    return true;
                }

                Opened = true;
                try
                {
                    whileOpen?.Invoke(top);
                }
                catch (Exception ex)
                {
                    _failure = ExceptionDispatchInfo.Capture(ex);
                }

                if (button is not null)
                {
                    ButtonsOf(top).Single(b => b.Text.TrimStart('_') == button).InvokeCommand(Command.Accept);
                }

                // A dialog the action left open would block the test run for ever: stop it and fail the test instead.
                _guard = app.AddTimeout(LeftOpenAfter, () =>
                {
                    if (ReferenceEquals(app.TopRunnableView, top))
                    {
                        _failure ??= ExceptionDispatchInfo.Capture(new InvalidOperationException($"{_waitingFor} was left open"));
                        app.RequestStop(top as IRunnable);
                    }

                    return false;
                });
                return false;
            });
        }

        // How long a dialog may stay open after the watch acted on it before the watch closes it and fails the test.
        private static readonly TimeSpan LeftOpenAfter = TimeSpan.FromSeconds(5);

        private object? _guard;

        /// <summary>True once the dialog was seen and answered.</summary>
        public bool Opened { get; private set; }

        /// <summary>Stops the watch, rethrows what it failed with, and asserts whether the dialog opened.</summary>
        public void Finish(bool expectOpened = true)
        {
            Dispose();
            _failure?.Throw();
            Assert.True(Opened == expectOpened, expectOpened ? $"{_waitingFor} did not open" : $"{_waitingFor} opened");
        }

        public void Dispose()
        {
            if (_timer is not null)
            {
                _app.RemoveTimeout(_timer);
            }

            if (_guard is not null)
            {
                _app.RemoveTimeout(_guard);
            }
        }
    }
}
