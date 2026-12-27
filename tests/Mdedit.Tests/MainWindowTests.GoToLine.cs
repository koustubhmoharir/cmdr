using Mdedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Editor.Document.Folding;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// Go to line, in both modes: Ctrl+G opens the <see cref="GoToLineDialog"/>, prefilled with the caret's line and selected, and Enter goes to
/// the line typed (clamped to the document). A line inside a fold opens it, in view mode and in edit mode. Esc, and a text that is not a
/// number, change nothing: the second keeps the dialog open with its message. The dialog is answered by <see cref="DialogWatch"/>.
/// </summary>
public sealed partial class MainWindowTests
{
    // Eighteen lines: the heading, a blank line, a paragraph, the section of the second heading, then the list of six items, and the empty line
    // after the final newline.
    private const string Lined = "# Install\n\nIntro text.\n\n## Linux\n\n- step one\n- step two\n\n## Windows\n\n- item a\n- item b\n- item c\n- item d\n- item e\n- item f\n";

    // The same lines without the final newline, so that the last line has text: a view's last line that is empty has no rendered text.
    private const string Unterminated = "# Install\n\nIntro text.\n\n## Linux\n\n- step one\n- step two\n\n## Windows\n\n- item a\n- item b\n- item c\n- item d\n- item e\n- item f";

    [Fact]
    public void In_view_mode_Ctrl_G_goes_to_the_typed_line_and_shows_it()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "12");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        // The list marker is not rendered text, so the caret is on the first rendered character of the item.
        Assert.Equal(Index(Lined, "item a"), session.Window.View.CursorOffset);
        Assert.True(session.Screens[^1].RowOf("item a") >= 0, "the line must be on screen");
    }

    [Fact]
    public void The_field_is_prefilled_with_the_caret_line_selected_and_typing_replaces_it()
    {
        OpenedFile file = Opened("notes.md", Lined);
        string? prefilled = null;
        int selected = -1;
        string? label = null;

        Run(
            file,
            40,
            12,
            (_, window) => window.View.PlaceCaret(Index(Lined, "item b"), null),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    prefilled = dialog.Field.Text;
                    selected = dialog.Field.SelectedLength;
                    label = dialog.Label.Text;
                    Type(app, "5");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        // The caret is on line 13 of 18: the field shows it, selected, and the label shows the range.
        Assert.Equal("13", prefilled);
        Assert.Equal(2, selected);
        Assert.Equal("Line (1–" + "18):", label);
    }

    [Fact]
    public void In_view_mode_a_line_inside_a_folded_section_unfolds_it()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.ToggleFold(window.View.Units[0]),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "8");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.False(session.Window.View.IsFolded(session.Window.View.Units[0]));
        Assert.Equal(Index(Lined, "step two"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void In_view_mode_a_blank_line_goes_to_the_next_rendered_character()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "2");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        // Line 2 is the blank line after the heading: the caret goes to the paragraph after it.
        Assert.Equal(Index(Lined, "Intro text."), session.Window.View.CursorOffset);
        Assert.True(session.Screens[^1].RowOf("Intro text.") >= 0, "the line must be on screen");
    }

    [Fact]
    public void In_view_mode_a_number_past_the_end_goes_to_the_last_line()
    {
        OpenedFile file = Opened("notes.md", Unterminated);

        Session session = Run(
            file,
            40,
            12,
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "99");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.Equal(Index(Unterminated, "item f"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void In_view_mode_0_goes_to_the_first_line()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.PlaceCaret(Index(Lined, "item f"), null),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "0");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.Equal(Index(Lined, "Install"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void In_view_mode_a_closing_fence_goes_to_a_rendered_character_on_screen()
    {
        const string fenced = "```\nlet x = 1;\n```\n\nAfter the fence.\n";
        OpenedFile file = Opened("notes.md", fenced);

        Session session = Run(
            file,
            40,
            12,
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "3");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        // The closing fence has no rendered text, so the caret goes to the paragraph after the block, as a blank line does.
        Assert.Equal(Index(fenced, "After the fence."), session.Window.View.CursorOffset);
        Assert.True(session.Screens[^1].RowOf("After the fence.") >= 0, "the caret's line must be on screen");
    }

    [Fact]
    public void In_edit_mode_Ctrl_G_puts_the_editor_caret_at_the_start_of_the_typed_line()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "12");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.True(session.Window.InEditMode);
        Assert.Equal(Index(Lined, "- item a"), session.Window.Editor.CaretOffset);
        Assert.True(session.Screens[^1].RowOf("item a") >= 0, "the line must be on screen");
    }

    [Fact]
    public void In_edit_mode_a_line_inside_a_folded_editor_fold_unfolds_it()
    {
        OpenedFile file = Opened("notes.md", Lined);
        FoldingSection? top = null;

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) =>
            {
                top = TopFolding(window);
                top.IsFolded = true;
            },
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Assert.True(top!.IsFolded, "the section must be folded before the line is gone to");
                    Type(app, "8");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.Equal(Index(Lined, "- step two"), session.Window.Editor.CaretOffset);
        Assert.False(top!.IsFolded);
    }

    [Fact]
    public void A_text_that_is_not_a_number_keeps_the_dialog_open_with_a_message_and_Esc_then_changes_nothing()
    {
        OpenedFile file = Opened("notes.md", Lined);
        int caret = Index(Lined, "item c");
        bool stillOpen = false;
        string? message = null;

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.PlaceCaret(caret, null),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    dialog.Field.Text = "abc";
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                    stillOpen = app.TopRunnableView == dialog;
                    message = dialog.Error.Text;
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.True(stillOpen);
        Assert.Equal(GoToLineDialog.NotANumber, message);
        Assert.Equal(caret, session.Window.View.CursorOffset);
    }

    [Fact]
    public void An_empty_field_on_Enter_keeps_the_dialog_open()
    {
        OpenedFile file = Opened("notes.md", Lined);
        bool stillOpen = false;

        Run(
            file,
            40,
            12,
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    dialog.Field.Text = string.Empty;
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                    stillOpen = app.TopRunnableView == dialog;
                    Assert.Equal(GoToLineDialog.NotANumber, dialog.Error.Text);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.True(stillOpen);
    }

    [Fact]
    public void Esc_in_the_go_to_line_dialog_changes_neither_the_view_caret_nor_the_top_line()
    {
        OpenedFile file = Opened("notes.md", Lined);
        int caret = Index(Lined, "item c");

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.View.PlaceCaret(caret, null),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "2");
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        // The screen after the caret was placed is the same as after the cancelled dialog: nothing scrolled.
        Assert.Equal(caret, session.Window.View.CursorOffset);
        Assert.Equal(session.Screens[1].Text(0), session.Screens[^1].Text(0));
        Assert.Equal(session.Screens[1].Text(1), session.Screens[^1].Text(1));
    }

    [Fact]
    public void Esc_in_the_go_to_line_dialog_changes_neither_the_editor_caret_nor_the_text()
    {
        OpenedFile file = Opened("notes.md", Lined);
        int caret = Index(Lined, "item c");

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt),
            (_, window) => window.Editor.PlaceCaret(caret, null),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "2");
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                });
                window.NewKeyDownEvent(MainWindow.GoToLineKey);
                goTo.Finish();
            });

        Assert.True(session.Window.InEditMode);
        Assert.Equal(caret, session.Window.Editor.CaretOffset);
        Assert.Equal(Lined, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void The_hints_show_Ctrl_G_Go_to_line_in_both_modes_where_the_row_has_room()
    {
        OpenedFile file = Opened("notes.md", Lined);

        // The view row with Read mode and the palette and quit keys at the right needs 124 columns to show Go to line.
        Session session = Run(
            file,
            130,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithAlt));

        Assert.Contains("^G Go to line", session.Screens[0].Text(11), StringComparison.Ordinal);
        Assert.Contains("^G Go to line", session.Screens[^1].Text(11), StringComparison.Ordinal);
    }

    // Types the characters of a number into the focused field, as the keyboard does.
    private static void Type(IApplication app, string text)
    {
        foreach (char character in text)
        {
            app.Keyboard.RaiseKeyDownEvent(new Key(character));
        }
    }

    // Watches for the go-to-line dialog. While it is open, the action runs. Then Esc closes it, unless the action has already closed it.
    private static DialogWatch WatchGoToLine(IApplication app, Action<GoToLineDialog> action) =>
        new(app, "the go-to-line dialog", view => view is GoToLineDialog, view =>
        {
            var dialog = (GoToLineDialog)view;
            try
            {
                action(dialog);
            }
            finally
            {
                if (app.TopRunnableView == dialog)
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                }

                if (app.TopRunnableView == dialog)
                {
                    app.RequestStop(dialog);
                }
            }
        }, null);
}
