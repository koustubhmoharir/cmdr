using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// Read mode: Ctrl+R shows the view read-only, from view mode or from edit mode, with the caret kept. Every key, paste and menu entry that would
/// change the text is refused with <see cref="MainWindow.ReadOnlyMessage"/> and changes nothing; copy, search, folding, links, table moves, the
/// palette without its editing commands, and a reload from disk work. The window opens in read mode when the run's display choice says so, and
/// the choice follows the mode.
/// </summary>
public sealed partial class MainWindowTests
{
    // The window of the read-mode tests: wide enough for the messages, and as tall as the others (the message line is row 10).
    private const int ReadWidth = 60;
    private const int ReadHeight = 12;

    // A document with a link, for Tab to move to a link.
    private const string ReadLink = "# Top\n\nSee [the notes](notes.md) here.\n";

    // Two sections with a paragraph each, for folding the first one.
    private const string ReadSections = "# A\n\nAlpha one.\n\n# B\n\nBeta one.\n";

    // Two paragraphs: the caret goes down from "beta" to "delta", at the same column (a single newline would be one paragraph, with no line below).
    private const string TwoLines = "Alpha beta\n\ngamma delta\n";

    // Forty numbered paragraphs, for a page down and the document's ends.
    private static readonly string Paged = string.Concat(Enumerable.Range(1, 40).Select(number => $"Line {number}.\n\n"));

    // ReadNested headings with a paragraph under each, for the folds and the heading levels.
    private const string ReadNested = "# One\n\nIntro.\n\n## Two\n\ntext here\n\n### Three\n\nMore text.\n";

    // An anchor link to the heading below it, and a last line that is not a link.
    private const string AnchorLink = "# Top\n\nSee [down](#end) here.\n\n# End\n\nDone.\n";

    // A file link to the file "other.md" of the test (see Other in MainWindowTests.Links.cs).
    private const string ReadLinkToOther = "See [other](other.md) here.\n";

    // A table wider than the 40-column window, for the table scroll keys.
    private const string WideTable = "| Abcdefghijklmnopqrst | Bcdefghijklmnopqrstu | Cdefghijklmnopqrstuv |\n|---|---|---|\n| one | two | three |\n\nAfter the table.\n";

    [Fact]
    public void Ctrl_R_from_view_mode_enters_read_mode_at_the_caret_and_says_so_in_the_title()
    {
        var display = new DisplayOptions { LineNumbers = false };

        Session session = RunReading(
            Opened("notes.md", Sentence),
            MainWindow.LargeFileBytes,
            display,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey));

        Assert.True(session.Window.InReadMode);
        Assert.False(session.Window.InEditMode);
        Assert.Equal(Index(Sentence, "beta"), session.Window.View.CursorOffset);
        Assert.Contains("notes.md ▾ [view]", session.Screens[^1].Text(0), StringComparison.Ordinal);
        Assert.True(display.ReadMode);
    }

    [Fact]
    public void Ctrl_R_from_edit_mode_shows_the_view_read_only_with_the_caret_kept()
    {
        var display = new DisplayOptions { LineNumbers = false };

        Session session = RunReading(
            Opened("notes.md", Sentence),
            MainWindow.LargeFileBytes,
            display,
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (_, window) => window.Editor.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey));

        Assert.True(session.Window.InReadMode);
        Assert.False(session.Window.InEditMode);
        Assert.Equal(Index(Sentence, "beta"), session.Window.View.CursorOffset);
        Assert.Contains("notes.md ▾ [view]", session.Screens[^1].Text(0), StringComparison.Ordinal);
        Assert.True(display.ReadMode);
    }

    [Fact]
    public void Ctrl_E_from_read_mode_goes_to_edit_mode_and_clears_the_run_choice()
    {
        var display = new DisplayOptions { LineNumbers = false };

        Session session = RunReading(
            Opened("notes.md", Sentence),
            MainWindow.LargeFileBytes,
            display,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey));

        Assert.True(session.Window.InEditMode);
        Assert.False(session.Window.InReadMode);
        Assert.False(display.ReadMode);
        Assert.Contains("[edit]", session.Screens[^1].Text(0), StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_R_in_read_mode_does_nothing()
    {
        var display = new DisplayOptions { LineNumbers = false, ReadMode = true };

        Session session = RunReading(
            Opened("notes.md", Sentence),
            MainWindow.LargeFileBytes,
            display,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey));

        Assert.True(session.Window.InReadMode);
        Assert.Equal(Index(Sentence, "beta"), session.Window.View.CursorOffset);
        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.True(display.ReadMode);
    }

    [Fact]
    public void Esc_in_read_mode_keeps_read_mode_and_the_window_open()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Esc));

        Assert.True(session.Window.InReadMode);
        Assert.False(session.Window.Stopped);
    }

    [Fact]
    public void ShowEditableView_leaves_read_mode_for_view_mode_where_typing_edits_again()
    {
        var display = new DisplayOptions { LineNumbers = false };

        Session session = RunReading(
            Opened("notes.md", Sentence),
            MainWindow.LargeFileBytes,
            display,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "gamma"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.ShowEditableView(),
            (_, window) => Type(window, "Z"));

        Assert.False(session.Window.InReadMode);
        Assert.False(session.Window.InEditMode);
        Assert.False(display.ReadMode);
        Assert.DoesNotContain("[view]", session.Screens[^1].Text(0), StringComparison.Ordinal);
        Assert.Equal("Alpha beta Zgamma.\n", session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void A_window_made_with_the_read_mode_choice_opens_in_read_mode()
    {
        var display = new DisplayOptions { LineNumbers = false, ReadMode = true };

        Session session = RunReading(Opened("notes.md", Sentence), MainWindow.LargeFileBytes, display, (_, _) => { });

        Assert.True(session.Window.InReadMode);
        Assert.False(session.Window.InEditMode);
        Assert.Contains("notes.md ▾ [view]", session.Screens[^1].Text(0), StringComparison.Ordinal);
        Assert.True(display.ReadMode);
    }

    [Fact]
    public void A_new_file_opens_in_edit_mode_even_with_the_read_mode_choice_and_keeps_the_choice_for_the_next_window()
    {
        string path = Path.Combine(NewFolder(), "new.md");
        var display = new DisplayOptions { LineNumbers = false, ReadMode = true };

        Session session = RunReading(NewFile(path), MainWindow.LargeFileBytes, display, (_, _) => { });

        Assert.True(session.Window.InEditMode);
        Assert.False(session.Window.InReadMode);
        Assert.True(display.ReadMode);
    }

    [Fact]
    public void A_large_file_opens_in_edit_mode_even_with_the_read_mode_choice_and_keeps_the_choice_for_the_next_window()
    {
        var display = new DisplayOptions { LineNumbers = false, ReadMode = true };

        Session session = RunReading(Opened("big.md", Sentence), limit: 4, display, (_, _) => { });

        Assert.True(session.Window.InEditMode);
        Assert.False(session.Window.InReadMode);
        Assert.True(display.ReadMode);
    }

    [Fact]
    public void Cancelling_the_large_file_question_from_edit_mode_keeps_edit_mode_and_read_mode_is_not_entered()
    {
        var display = new DisplayOptions { LineNumbers = false };

        Session session = RunReading(
            Opened("big.md", Sentence),
            limit: 4,
            display,
            (app, window) =>
            {
                using var prompt = new DialogWatch(app, "the large-file question", IsDialogTitled("Large file"), null, "Cancel");
                window.NewKeyDownEvent(MainWindow.ReadKey);
                prompt.Finish();
            });

        Assert.True(session.Window.InEditMode);
        Assert.False(session.Window.InReadMode);
        Assert.False(display.ReadMode);
    }

    [Fact]
    public void Typing_a_letter_in_read_mode_changes_nothing_and_says_the_text_is_read_only()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => Type(window, "Z"));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Backspace_in_read_mode_with_no_previous_file_changes_nothing_and_says_so()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Backspace));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.NoPreviousFile, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Delete_in_read_mode_changes_nothing_and_says_the_text_is_read_only()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Delete));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Enter_in_read_mode_off_a_link_changes_nothing_and_says_nothing()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Enter));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.False(session.Window.Message.HasMessage);
    }

    [Fact]
    public void Enter_in_a_table_cell_in_read_mode_adds_no_row_and_says_nothing()
    {
        Session session = Run(
            Opened("notes.md", Plain),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Plain, "1"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Enter));

        Assert.Equal(Plain, session.Window.Editor.Buffer.Text);
        Assert.False(session.Window.Message.HasMessage);
    }

    [Fact]
    public void Ctrl_V_in_read_mode_pastes_nothing_and_says_the_text_is_read_only()
    {
        var clipboard = new FakeClipboard();
        clipboard.SetClipboardData("gamma ");

        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (app, window) =>
            {
                app.Driver!.Clipboard = clipboard;
                window.View.PlaceCaret(Index(Sentence, "beta"), null);
            },
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.V.WithCtrl));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Ctrl_X_in_read_mode_cuts_nothing_copies_nothing_and_says_the_text_is_read_only()
    {
        var written = new List<string>();
        int beta = Index(Sentence, "beta");

        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) =>
            {
                window.WriteRaw = written.Add;
                window.View.SelectRange(new SourceRange(beta, beta + 4));
            },
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.X.WithCtrl));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Empty(written);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void A_bracketed_paste_in_read_mode_changes_nothing_and_says_the_text_is_read_only()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (app, _) => app.RaisePasteEvent("**big** "));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Ctrl_Z_in_read_mode_keeps_an_edit_made_in_view_mode_before_it()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "gamma"), null),
            (_, window) => Type(window, "Z"),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Z.WithCtrl));

        Assert.Equal("Alpha beta Zgamma.\n", session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Ctrl_Y_in_read_mode_does_not_redo_an_edit_undone_in_view_mode()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "gamma"), null),
            (_, window) => Type(window, "Z"),
            (_, window) => window.NewKeyDownEvent(Key.Z.WithCtrl),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Y.WithCtrl));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void F2_on_a_table_cell_in_read_mode_opens_no_field_and_says_the_text_is_read_only()
    {
        Session session = Run(
            Opened("notes.md", Plain),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Plain, "22"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.F2),
            (_, window) => Type(window, "Z"));

        Assert.Equal(Plain, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Alt_Down_on_a_table_cell_in_read_mode_moves_no_row_and_says_the_text_is_read_only()
    {
        Session session = Run(
            Opened("notes.md", Plain),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Plain, "1"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.CursorDown.WithAlt));

        Assert.Equal(Plain, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void The_table_menu_key_in_read_mode_opens_no_menu_and_says_the_text_is_read_only()
    {
        Session session = Run(
            Opened("notes.md", Plain),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Plain, "1"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(MainWindow.TableMenuKey));

        Assert.Equal(Plain, session.Window.Editor.Buffer.Text);
        Assert.DoesNotContain("Insert row", Whole(session.Screens[^1]), StringComparison.Ordinal);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Ctrl_C_in_read_mode_copies_the_selection()
    {
        var written = new List<string>();
        int beta = Index(Sentence, "beta");

        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) =>
            {
                window.WriteRaw = written.Add;
                window.View.SelectRange(new SourceRange(beta, beta + 4));
            },
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.C.WithCtrl));

        Assert.Equal(new[] { Osc52.Build("beta") }, written);
        Assert.Equal(MainWindow.CopiedText, session.Screens[^1].Text(MessageRow));
        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void Alt_Z_in_read_mode_folds_the_section_at_the_caret()
    {
        Session session = Run(
            Opened("notes.md", ReadSections),
            ReadWidth,
            ReadHeight,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(RenderedView.ToggleFoldKey));

        Assert.Contains(session.Screens, screen => Whole(screen).Contains("Alpha one.", StringComparison.Ordinal));
        Assert.DoesNotContain("Alpha one.", Whole(session.Screens[^1]), StringComparison.Ordinal);
    }

    [Fact]
    public void Tab_in_read_mode_moves_to_the_next_link()
    {
        Session session = Run(
            Opened("notes.md", ReadLink),
            ReadWidth,
            ReadHeight,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Tab));

        Assert.NotNull(session.Window.View.CaretLink);
        Assert.Equal(ReadLink, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void Tab_in_read_mode_moves_to_the_next_table_cell_and_changes_nothing()
    {
        Session session = Run(
            Opened("notes.md", Plain),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Plain, "1"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Tab));

        Assert.Equal(Index(Plain, "22"), session.Window.View.CursorOffset);
        Assert.Equal(Plain, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void The_context_menu_in_read_mode_has_no_Cut_or_Paste()
    {
        var clipboard = new FakeClipboard();
        clipboard.SetClipboardData("gamma ");
        int beta = Index(Sentence, "beta");

        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (app, window) =>
            {
                app.Driver!.Clipboard = clipboard;
                window.NewKeyDownEvent(MainWindow.ReadKey);
                window.View.SelectRange(new SourceRange(beta, beta + 4));
                // The right-click is on "beta", inside the selection, so the selection stays and Cut would be listed in view mode.
                window.View.HandleMouse(new Mouse { Flags = MouseFlags.RightButtonClicked, Position = new(7, 0), ScreenPosition = new(5, 3) });
            });

        string screen = Whole(session.Screens[^1]);
        Assert.Contains("Copy text", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("Cut", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("Paste", screen, StringComparison.Ordinal);
    }

    [Fact]
    public void The_palette_in_read_mode_lists_no_editing_command_and_no_read_mode_entry()
    {
        List<string> labels = [];

        Run(
            Opened("notes.md", PaletteNotes),
            80,
            12,
            (app, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (app, window) =>
            {
                using var palette = WatchPalette(app, dialog => labels.AddRange(dialog.Rows.Select(row => row.Label)));
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.Contains(labels, label => label.StartsWith("Save", StringComparison.Ordinal));
        Assert.Contains(labels, label => label.StartsWith("Edit source", StringComparison.Ordinal));
        foreach (string editing in new[] { "Cut", "Paste", "Undo", "Redo", "Read mode", "Edit cell", "Table menu", "Move row", "Move column" })
        {
            Assert.DoesNotContain(labels, label => label.StartsWith(editing, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_palette_in_view_mode_lists_Read_mode_with_its_key()
    {
        List<string> labels = [];

        Run(
            Opened("notes.md", PaletteNotes),
            80,
            12,
            (app, _) =>
            {
                using var palette = WatchPalette(app, dialog => labels.AddRange(dialog.Rows.Select(row => row.Label)));
                app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
                palette.Finish();
            });

        Assert.Contains(labels, label => label.StartsWith("Read mode", StringComparison.Ordinal) && label.EndsWith("^R", StringComparison.Ordinal));
    }

    [Fact]
    public void A_reload_from_disk_in_read_mode_replaces_the_text_and_stays_in_read_mode()
    {
        OpenedFile file = Opened("notes.md", Sentence);

        Session session = Run(
            file,
            ReadWidth,
            ReadHeight,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) =>
            {
                File.WriteAllText(file.Path, Changed);
                window.CheckExternalChange();
            });

        Assert.Equal(Changed, session.Window.Editor.Buffer.Text);
        Assert.True(session.Window.InReadMode);
        Assert.False(session.Window.InEditMode);
        Assert.Contains("▾ Two", session.Screens[^1].Text(1), StringComparison.Ordinal);
    }

    [Fact]
    public void The_hints_row_of_read_mode_names_the_bare_keys_first_and_keeps_the_quit_key_at_the_right()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey));

        string row = session.Screens[^1].Text(ReadHeight - 1);
        // The row is cut at the window's width, so its end is the first hints that fit, then the quit key at the right.
        Assert.StartsWith("e Edit  / Find  c Copy  z Fold", row, StringComparison.Ordinal);
        Assert.Contains("^Q Quit", row, StringComparison.Ordinal);
    }

    [Fact]
    public void The_bare_keys_h_j_k_l_move_the_caret_as_the_arrows_do()
    {
        OpenedFile file = Opened("notes.md", TwoLines);

        foreach ((string bare, Key arrow) in new[] { ("h", Key.CursorLeft), ("j", Key.CursorDown), ("k", Key.CursorUp), ("l", Key.CursorRight) })
        {
            Assert.Equal(
                StateAfter(file, At(TwoLines, "beta"), Read, Press(arrow)),
                StateAfter(file, At(TwoLines, "beta"), Read, Typed(bare)));
        }

        Assert.Equal(Index(TwoLines, "delta"), StateAfter(file, At(TwoLines, "beta"), Read, Typed("j")).Caret);
    }

    [Fact]
    public void The_bare_keys_w_and_b_move_by_word_as_Ctrl_Right_and_Ctrl_Left_do()
    {
        OpenedFile file = Opened("notes.md", Sentence);

        Assert.Equal(
            StateAfter(file, At(Sentence, "beta"), Read, Press(Key.CursorRight.WithCtrl)),
            StateAfter(file, At(Sentence, "beta"), Read, Typed("w")));
        Assert.Equal(
            StateAfter(file, At(Sentence, "gamma"), Read, Press(Key.CursorLeft.WithCtrl)),
            StateAfter(file, At(Sentence, "gamma"), Read, Typed("b")));
        Assert.Equal(Index(Sentence, "gamma"), StateAfter(file, At(Sentence, "beta"), Read, Typed("w")).Caret);
    }

    [Fact]
    public void The_shifted_keys_H_J_K_L_select_as_Shift_with_the_arrows_does()
    {
        OpenedFile file = Opened("notes.md", TwoLines);

        foreach ((string bare, Key arrow, string from) in new[]
                 {
                     ("H", Key.CursorLeft, "beta"),
                     ("J", Key.CursorDown, "beta"),
                     ("K", Key.CursorUp, "delta"),
                     ("L", Key.CursorRight, "beta"),
                 })
        {
            Assert.Equal(
                StateAfter(file, At(TwoLines, from), Read, Press(arrow.WithShift)),
                StateAfter(file, At(TwoLines, from), Read, Typed(bare)));

            Session session = Run(file, ReadWidth, ReadHeight, At(TwoLines, from), Read, Typed(bare));
            Assert.NotNull(session.Window.View.SelectionRange);
        }
    }

    [Fact]
    public void The_shifted_W_and_B_select_by_word_as_Ctrl_Shift_Right_and_Left_do()
    {
        OpenedFile file = Opened("notes.md", Sentence);

        Assert.Equal(
            StateAfter(file, At(Sentence, "beta"), Read, Press(Key.CursorRight.WithCtrl.WithShift)),
            StateAfter(file, At(Sentence, "beta"), Read, Typed("W")));
        Assert.Equal(
            StateAfter(file, At(Sentence, "gamma"), Read, Press(Key.CursorLeft.WithCtrl.WithShift)),
            StateAfter(file, At(Sentence, "gamma"), Read, Typed("B")));

        Session session = Run(file, ReadWidth, ReadHeight, At(Sentence, "beta"), Read, Typed("W"));
        Assert.NotNull(session.Window.View.SelectionRange);
    }

    [Fact]
    public void Ctrl_J_and_Ctrl_K_scroll_without_moving_the_caret_as_Ctrl_Down_and_Ctrl_Up_do()
    {
        OpenedFile file = Opened("notes.md", Paged);

        // The caret on the second line: a scroll keeps it on screen only when its row stays inside the viewport.
        Assert.Equal(
            StateAfter(file, At(Paged, "Line 2."), Read, Press(Key.CursorDown.WithCtrl)),
            StateAfter(file, At(Paged, "Line 2."), Read, Press(Key.J.WithCtrl)));
        Assert.Equal(
            StateAfter(file, At(Paged, "Line 2."), Read, Press(Key.CursorDown.WithCtrl), Press(Key.CursorUp.WithCtrl)),
            StateAfter(file, At(Paged, "Line 2."), Read, Press(Key.J.WithCtrl), Press(Key.K.WithCtrl)));

        // A Unix terminal's Ctrl+J is a line feed, which the driver reads as Ctrl+Enter: in read mode it scrolls too.
        Assert.Equal(
            StateAfter(file, At(Paged, "Line 2."), Read, Press(Key.CursorDown.WithCtrl)),
            StateAfter(file, At(Paged, "Line 2."), Read, Press(Key.Enter.WithCtrl)));

        Session before = Run(file, ReadWidth, ReadHeight, At(Paged, "Line 2."), Read);
        Session after = Run(file, ReadWidth, ReadHeight, At(Paged, "Line 2."), Read, Press(Key.J.WithCtrl));
        Assert.Equal(before.Window.View.TopLine + 1, after.Window.View.TopLine);
        Assert.Equal(before.Window.View.CursorOffset, after.Window.View.CursorOffset);
    }

    [Fact]
    public void The_bare_Space_pages_down_as_PageDown_does_and_the_bare_g_and_G_go_to_the_ends_as_Ctrl_Home_and_Ctrl_End_do()
    {
        OpenedFile file = Opened("notes.md", Paged);

        Assert.Equal(
            StateAfter(file, Read, Press(Key.PageDown)),
            StateAfter(file, Read, Typed(" ")));
        Assert.Equal(
            StateAfter(file, At(Paged, "Line 20."), Read, Press(Key.Home.WithCtrl)),
            StateAfter(file, At(Paged, "Line 20."), Read, Typed("g")));
        Assert.Equal(
            StateAfter(file, At(Paged, "Line 20."), Read, Press(Key.End.WithCtrl)),
            StateAfter(file, At(Paged, "Line 20."), Read, Typed("G")));
        Assert.NotEqual(0, StateAfter(file, Read, Typed(" ")).Caret);
    }

    [Fact]
    public void The_bare_slash_opens_the_search_and_the_bare_n_and_N_find_as_F3_and_Shift_F3_do()
    {
        OpenedFile file = Opened("notes.md", Found);

        bool searchOpen = false;
        bool fieldFocus = false;
        Run(
            file,
            ReadWidth,
            ReadHeight,
            Read,
            Typed("/"),
            (_, window) =>
            {
                searchOpen = window.Search.IsOpen;
                fieldFocus = window.Search.Bar.HasFieldFocus;
            });
        Assert.True(searchOpen);
        Assert.True(fieldFocus);
        Assert.Equal(
            StateAfter(file, Read, Press(Key.F.WithCtrl)),
            StateAfter(file, Read, Typed("/")));

        // Typing the word selects its first match; n then goes to the next one, so the caret moves.
        int first = StateAfter(file, Read, Press(Key.F.WithCtrl), Typed("web"), FocusDocument).Caret;
        Assert.NotEqual(first, StateAfter(file, Read, Press(Key.F.WithCtrl), Typed("web"), FocusDocument, Typed("n")).Caret);
        Assert.Equal(
            StateAfter(file, Read, Press(Key.F.WithCtrl), Typed("web"), FocusDocument, Press(Key.F3)),
            StateAfter(file, Read, Press(Key.F.WithCtrl), Typed("web"), FocusDocument, Typed("n")));
        Assert.Equal(
            StateAfter(file, Read, Press(Key.F.WithCtrl), Typed("web"), FocusDocument, Press(Key.F3.WithShift)),
            StateAfter(file, Read, Press(Key.F.WithCtrl), Typed("web"), FocusDocument, Typed("N")));
    }

    [Fact]
    public void The_bare_colon_goes_to_a_line_as_Ctrl_G_does()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (app, window) =>
            {
                using var goTo = WatchGoToLine(app, dialog =>
                {
                    Type(app, "12");
                    app.Keyboard.RaiseKeyDownEvent(Key.Enter);
                });
                window.NewKeyDownEvent(new Key(':'));
                goTo.Finish();
            });

        Assert.Equal(Index(Lined, "item a"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void The_bare_c_and_C_copy_as_Ctrl_C_and_Alt_C_do()
    {
        OpenedFile file = Opened("notes.md", Copyable);
        int bold = Copyable.IndexOf("bold", StringComparison.Ordinal);
        var selection = new SourceRange(bold, bold + 4);

        Assert.Equal(Osc52.Build("bold"), Copied(file, selection, Typed("c")).Written);
        Assert.Equal(Copied(file, selection, Press(Key.C.WithCtrl)), Copied(file, selection, Typed("c")));
        Assert.Equal(Copied(file, selection, Press(Key.C.WithAlt)), Copied(file, selection, Typed("C")));
        Assert.Equal(Osc52.Build("**bold**"), Copied(file, selection, Typed("C")).Written);
    }

    [Fact]
    public void The_bare_z_and_the_digits_fold_and_show_levels_as_Alt_Z_and_the_Alt_digits_do()
    {
        OpenedFile file = Opened("notes.md", ReadNested);

        Assert.NotEqual(
            StateAfter(file, At(ReadNested, "text"), Read).Screen,
            StateAfter(file, At(ReadNested, "text"), Read, Typed("z")).Screen);
        Assert.Equal(
            StateAfter(file, At(ReadNested, "text"), Read, Press(RenderedView.ToggleFoldKey)),
            StateAfter(file, At(ReadNested, "text"), Read, Typed("z")));
        foreach (char digit in "0123456")
        {
            Assert.Equal(
                StateAfter(file, At(ReadNested, "text"), Read, Press(new Key(digit).WithAlt)),
                StateAfter(file, At(ReadNested, "text"), Read, Typed(digit.ToString())));
        }
    }

    [Fact]
    public void The_bare_o_opens_the_outline_as_Alt_O_does()
    {
        OpenedFile file = Opened("notes.md", Lined);
        bool opened = false;

        Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (app, window) =>
            {
                using var outline = WatchOutline(app, _ => opened = true);
                app.Keyboard.RaiseKeyDownEvent(new Key('o'));
                outline.Finish();
            });

        Assert.True(opened);
    }

    [Fact]
    public void The_bare_less_and_greater_scroll_the_table_at_the_caret_and_back_as_its_marker_does()
    {
        Session session = Run(
            Opened("notes.md", WideTable),
            40,
            12,
            (_, window) => window.View.PlaceCaret(Index(WideTable, "Abcdef"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => Type(window, ">"),
            (_, window) => Type(window, "<"));

        Assert.NotEqual(Whole(session.Screens[2]), Whole(session.Screens[3]));
        Assert.Equal(Whole(session.Screens[2]), Whole(session.Screens[4]));
    }

    [Fact]
    public void The_bare_e_shows_the_view_where_typing_edits_again()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "gamma"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => Type(window, "e"),
            (_, window) => Type(window, "Z"));

        Assert.False(session.Window.InReadMode);
        Assert.False(session.Window.InEditMode);
        Assert.Equal("Alpha beta Zgamma.\n", session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void The_bare_Enter_follows_the_link_at_the_caret_as_Ctrl_Enter_does_in_view_mode()
    {
        OpenedFile file = Opened("notes.md", AnchorLink);
        int link = Index(AnchorLink, "down");

        // The screens differ in the title's [view] tag only, so the caret is compared.
        Assert.Equal(
            StateAfter(file, At(AnchorLink, "down"), Press(Key.Enter.WithCtrl)).Caret,
            StateAfter(file, At(AnchorLink, "down"), Read, Press(Key.Enter)).Caret);
        Assert.NotEqual(link, StateAfter(file, At(AnchorLink, "down"), Read, Press(Key.Enter)).Caret);
    }

    [Fact]
    public void The_bare_Enter_off_a_link_does_nothing_and_says_nothing()
    {
        Session session = Run(
            Opened("notes.md", AnchorLink),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(AnchorLink, "Done"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.Enter));

        Assert.Equal(AnchorLink, session.Window.Editor.Buffer.Text);
        Assert.False(session.Window.Message.HasMessage);
        Assert.False(session.Window.Stopped);
    }

    [Fact]
    public void An_unbound_letter_in_read_mode_is_refused_with_the_read_only_message()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => Type(window, "x"));

        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
        Assert.Equal(MainWindow.ReadOnlyMessage, session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Letters_typed_into_the_search_bar_in_read_mode_go_into_its_field_and_not_to_the_commands()
    {
        Session session = Run(
            Opened("notes.md", Sentence),
            ReadWidth,
            ReadHeight,
            (_, window) => window.View.PlaceCaret(Index(Sentence, "beta"), null),
            (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
            (_, window) => window.NewKeyDownEvent(Key.F.WithCtrl),
            (_, window) => Type(window, "hjkl /ne"));

        Assert.Equal("hjkl /ne", session.Window.Search.Bar.Query.Text);
        Assert.Equal(Index(Sentence, "beta"), session.Window.View.CursorOffset);
        Assert.False(session.Window.Message.HasMessage);
        Assert.Equal(Sentence, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void A_plain_click_on_a_link_in_read_mode_follows_it()
    {
        string dir = NewFolder();
        string notesPath = Write(dir, "notes.md", ReadLinkToOther);
        Write(dir, "other.md", Other);

        Session session = RunLinkedWith(
            MdeditHost.Load(notesPath),
            back: new BackStack(),
            steps:
            [
                (_, window) => window.View.PlaceCaret(Index(ReadLinkToOther, "other"), null),
                (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
                (_, window) => ClickAtCaret(window),
            ]);

        Assert.True(session.Window.Stopped);
        Assert.Equal(Path.Combine(dir, "other.md"), session.Window.SwitchTo!.Path);
    }

    [Fact]
    public void A_plain_click_on_a_link_in_view_mode_only_places_the_caret()
    {
        string dir = NewFolder();
        string notesPath = Write(dir, "notes.md", ReadLinkToOther);
        Write(dir, "other.md", Other);

        Session session = RunLinkedWith(
            MdeditHost.Load(notesPath),
            back: new BackStack(),
            steps:
            [
                (_, window) => window.View.PlaceCaret(Index(ReadLinkToOther, "other"), null),
                (_, window) => ClickAtCaret(window),
            ]);

        Assert.False(session.Window.Stopped);
        Assert.Null(session.Window.SwitchTo);
        Assert.Equal(Index(ReadLinkToOther, "other"), session.Window.View.CursorOffset);
    }

    [Fact]
    public void A_drag_from_a_link_in_read_mode_selects_and_follows_nothing()
    {
        string dir = NewFolder();
        string notesPath = Write(dir, "notes.md", ReadLinkToOther);
        Write(dir, "other.md", Other);

        Session session = RunLinkedWith(
            MdeditHost.Load(notesPath),
            back: new BackStack(),
            steps:
            [
                (_, window) => window.View.PlaceCaret(Index(ReadLinkToOther, "other"), null),
                (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey),
                (_, window) => DragFromCaret(window, columns: 2),
            ]);

        Assert.False(session.Window.Stopped);
        Assert.NotNull(session.Window.View.SelectionRange);
    }

    // ----- Steps and states of the bare-key and click tests -----

    // The read-mode key that Ctrl+R sends, as a step.
    private static readonly Action<IApplication, MainWindow> Read = (_, window) => window.NewKeyDownEvent(MainWindow.ReadKey);

    // The focus back to the document from the search bar, as the palette and the Esc of the bar do.
    private static readonly Action<IApplication, MainWindow> FocusDocument = (_, window) => ((ISearchHost)window).FocusDocument();

    // The caret at the first occurrence of a word of a text.
    private static Action<IApplication, MainWindow> At(string text, string find) => (_, window) => window.View.PlaceCaret(Index(text, find), null);

    // A key sent to the window, as a modifier key or a function key is.
    private static Action<IApplication, MainWindow> Press(Key key) => (_, window) => window.NewKeyDownEvent(key);

    // Characters typed into the window, one key each, as the terminal sends them.
    private static Action<IApplication, MainWindow> Typed(string text) => (_, window) => Type(window, text);

    // The caret, the text and the whole screen after the steps: two runs that end in the same state did the same thing.
    private static (string Screen, int Caret, string Text) StateAfter(OpenedFile file, params Action<IApplication, MainWindow>[] steps)
    {
        Session session = Run(file, ReadWidth, ReadHeight, steps);
        return (Whole(session.Screens[^1]), session.Window.View.CursorOffset, session.Window.Editor.Buffer.Text);
    }

    // The clipboard writes and the message after a copy of the selection, the copy being the given steps (in read mode).
    private static (string Written, string Message) Copied(OpenedFile file, SourceRange selection, Action<IApplication, MainWindow> copy)
    {
        var written = new List<string>();
        Session session = Run(
            file,
            ReadWidth,
            ReadHeight,
            (_, window) =>
            {
                window.WriteRaw = written.Add;
                window.View.SelectRange(selection);
            },
            Read,
            copy);
        return (string.Join("\n", written), session.Screens[^1].Text(MessageRow));
    }

    // A press and a release at the caret's cell, as a click on it sends them.
    private static void ClickAtCaret(MainWindow window)
    {
        Mouse press = CaretClick(window.View, MouseFlags.None);
        window.View.HandleMouse(press);
        window.View.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonReleased, Position = press.Position });
    }

    // A press at the caret's cell, a motion the given columns to the right, and the release: a drag from the caret's cell.
    private static void DragFromCaret(MainWindow window, int columns)
    {
        Mouse press = CaretClick(window.View, MouseFlags.None);
        var end = new System.Drawing.Point(press.Position!.Value.X + columns, press.Position.Value.Y);
        window.View.HandleMouse(press);
        window.View.HandleMouse(new Mouse { Flags = MouseFlags.PositionReport | MouseFlags.LeftButtonPressed, Position = end });
        window.View.HandleMouse(new Mouse { Flags = MouseFlags.LeftButtonReleased, Position = end });
    }

    // The window of the read-mode tests with the display choices and the size limit that the test gives, and the steps of the test.
    private static Session RunReading(OpenedFile file, long limit, DisplayOptions display, params Action<IApplication, MainWindow>[] steps)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(ReadWidth, ReadHeight);
        using var window = new MainWindow(file, () => (PickOutcome.Back, null), (_, _) => () => { }, limit, display: display);
        List<TerminalScreen> screens = TerminalHarness.RunWindow(
            app,
            window,
            ReadWidth,
            ReadHeight,
            steps.Select(step => (Action)(() => step(app, window))).ToArray());
        return new Session(screens, window);
    }

    [Fact]
    public void A_window_started_in_source_opens_in_edit_mode_and_leaves_the_run_read_mode_choice_alone()
    {
        var display = new DisplayOptions { LineNumbers = false, ReadMode = false };
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(ReadWidth, ReadHeight);
        using var window = new MainWindow(Opened("notes.md", Sentence), () => (PickOutcome.Back, null), (_, _) => () => { }, MainWindow.LargeFileBytes, display: display, startInSource: true);

        Assert.True(window.InEditMode);
        Assert.False(window.InReadMode);
        Assert.False(display.ReadMode);
    }

    // The whole screen as one string, for checks that a text is or is not shown anywhere.
    private static string Whole(TerminalScreen screen) => string.Join("\n", Enumerable.Range(0, ReadHeight).Select(screen.Text));
}
