using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor;
using Terminal.Gui.Editor.Document.Folding;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The text area as typed, pasted and drawn: the keys go through the application's keyboard to the focused view, the pastes go through
/// the application's paste path, and the screen is read back after each step.
/// </summary>
[Collection("Terminal GUI")]
public sealed class TextAreaTests
{
    [Fact]
    public void Defaults_are_no_auto_indent_no_tab_spaces_tabs_moving_focus_and_line_feed_breaks()
    {
        var area = new TextArea();

        Assert.Null(area.IndentationStrategy);
        Assert.False(area.ConvertTabsToSpaces);
        Assert.False(area.TabInserts);
        Assert.Equal("\n", area.LineBreak);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\n\n")]
    [InlineData("\n\r")]
    [InlineData("\t")]
    public void A_line_break_other_than_LF_CRLF_or_CR_is_rejected(string value)
    {
        var area = new TextArea();

        Assert.Throws<ArgumentException>(() => area.LineBreak = value);
        Assert.Equal("\n", area.LineBreak);
    }

    [Fact]
    public void A_null_line_break_is_rejected()
    {
        var area = new TextArea();

        Assert.Throws<ArgumentNullException>(() => area.LineBreak = null!);
    }

    [Fact]
    public void Enter_after_an_indented_line_does_not_indent_the_new_line()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "    indented";
                f.Area.CaretOffset = "    indented".Length;
            },
            () =>
            {
                f.Press(Key.Enter);
                Assert.Equal("    indented\n", f.Area.Text);
            });
    }

    [Fact]
    public void Enter_inserts_the_line_break_as_CRLF_exactly()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab";
                f.Area.CaretOffset = 2;
                f.Area.LineBreak = "\r\n";
            },
            () =>
            {
                f.Press(Key.Enter);
                Assert.Equal("ab\r\n", f.Area.Text);
            });
    }

    [Fact]
    public void Enter_over_a_selection_replaces_it_and_one_undo_restores_it()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
                SelectForward(f, 5);
                Assert.Equal("world", f.Area.SelectedText);
            },
            () =>
            {
                f.Press(Key.Enter);
                Assert.Equal("hello \n", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Z.WithCtrl);
                Assert.Equal("hello world", f.Area.Text);
            });
    }

    [Fact]
    public void Ctrl_V_writes_each_line_break_of_the_clipboard_as_the_line_break()
    {
        using var f = new Fixture();
        f.Clipboard.SetClipboardData("a\r\nb\rc\nd");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "";
                f.Area.CaretOffset = 0;
            },
            () =>
            {
                f.Press(Key.V.WithCtrl);
                Assert.Equal("a\nb\nc\nd", f.Area.Text);
            },
            () =>
            {
                f.Area.Text = "";
                f.Area.CaretOffset = 0;
                f.Area.LineBreak = "\r\n";
                f.Press(Key.V.WithCtrl);
                Assert.Equal("a\r\nb\r\nc\r\nd", f.Area.Text);
            });
    }

    [Fact]
    public void A_terminal_paste_inserts_its_payload_and_not_the_clipboard()
    {
        using var f = new Fixture();
        f.Clipboard.SetClipboardData("CLIPBOARD");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "";
                f.Area.CaretOffset = 0;
            },
            () =>
            {
                f.App.RaisePasteEvent("p1\r\np2\rp3\np4");
                Assert.Equal("p1\np2\np3\np4", f.Area.Text);
            },
            () =>
            {
                f.Area.Text = "";
                f.Area.CaretOffset = 0;
                f.Area.LineBreak = "\r\n";
                f.App.RaisePasteEvent("q1\nq2");
                Assert.Equal("q1\r\nq2", f.Area.Text);
            });
    }

    [Fact]
    public void A_paste_over_a_selection_replaces_it_and_one_undo_restores_it()
    {
        using var f = new Fixture();
        f.Clipboard.SetClipboardData("X\nY");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
                SelectForward(f, 5);
                Assert.Equal("world", f.Area.SelectedText);
            },
            () =>
            {
                f.Press(Key.V.WithCtrl);
                Assert.Equal("hello X\nY", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Z.WithCtrl);
                Assert.Equal("hello world", f.Area.Text);
            });
    }

    [Fact]
    public void A_terminal_paste_over_a_selection_replaces_it()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
                SelectForward(f, 5);
            },
            () =>
            {
                f.App.RaisePasteEvent("X\r\nY");
                Assert.Equal("hello X\nY", f.Area.Text);
            });
    }

    [Fact]
    public void Single_line_pastes_and_typed_text_are_drawn_right_after_the_step()
    {
        using var f = new Fixture();
        f.Clipboard.SetClipboardData("abc");

        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "";
                f.Area.CaretOffset = 0;
            },
            () => f.Press(Key.V.WithCtrl),
            () => f.App.RaisePasteEvent("xyz"),
            () => f.Press((Key)'q'));

        Assert.Equal(0, screens[2].RowOf("abc"));
        Assert.Equal("abc", screens[2].Text(0));
        Assert.Equal("abcxyz", screens[3].Text(0));
        Assert.Equal("abcxyzq", screens[4].Text(0));
    }

    [Fact]
    public void A_tab_is_drawn_to_the_next_multiple_of_four_columns()
    {
        using var f = new Fixture();

        List<TerminalScreen> screens = f.Run(() => f.Area.Text = "a\tb\nabcd\te");

        Assert.Equal("a   b", screens[1].Text(0));
        Assert.Equal("abcd    e", screens[1].Text(1));
    }

    [Fact]
    public void Enter_and_pastes_change_nothing_when_read_only()
    {
        using var f = new Fixture();
        f.Clipboard.SetClipboardData("x");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "abc";
                f.Area.CaretOffset = 3;
                f.Area.ReadOnly = true;
            },
            () =>
            {
                f.Press(Key.Enter);
                f.Press(Key.V.WithCtrl);
                f.App.RaisePasteEvent("y");
                Assert.Equal("abc", f.Area.Text);
                Assert.True(f.Area.HasFocus);
            });
    }

    [Fact]
    public void Find_Replace_and_Collapse_keys_are_unbound_and_not_handled()
    {
        using var f = new Fixture();
        Key[] keys = [Key.F.WithCtrl, Key.F3, Key.F3.WithShift, Key.H.WithCtrl, Key.M.WithCtrl];
        int finds = 0;
        int replaces = 0;
        f.Area.FindRequested += (_, _) => finds++;
        f.Area.ReplaceRequested += (_, _) => replaces++;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello";
            },
            () =>
            {
                foreach (Key key in keys)
                {
                    Assert.Empty(f.Area.KeyBindings.GetCommands(key));
                    Assert.False(f.Area.NewKeyDownEvent(key), key.ToString());
                }

                Assert.Equal(0, finds);
                Assert.Equal(0, replaces);
                Assert.Equal("hello", f.Area.Text);
            });
    }

    [Fact]
    public void Ctrl_W_deletes_the_word_before_the_caret_as_Ctrl_Backspace_does()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "select name from";
                f.Area.CaretOffset = 16;
            },
            () =>
            {
                f.Press(Key.W.WithCtrl);
                Assert.Equal("select name ", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Backspace.WithCtrl);
                Assert.Equal("select ", f.Area.Text);
            });
    }

    [Fact]
    public void Ctrl_Right_at_the_end_of_a_line_moves_to_the_start_of_the_next_line()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\nef gh";
                f.Area.CaretOffset = 3;
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(5, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(6, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Ctrl_Left_at_the_start_of_a_line_moves_to_the_end_of_the_line_above()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\nef gh";
                f.Area.CaretOffset = 6;
            },
            () =>
            {
                f.Press(Key.CursorLeft.WithCtrl);
                Assert.Equal(5, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Ctrl_Right_mid_line_keeps_the_editor_word_move_and_stops_at_the_line_end()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\nef gh";
                f.Area.CaretOffset = 0;
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(3, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(5, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Ctrl_Left_mid_line_keeps_the_editor_word_move()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\nef gh";
                f.Area.CaretOffset = 5;
            },
            () =>
            {
                f.Press(Key.CursorLeft.WithCtrl);
                Assert.Equal(3, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorLeft.WithCtrl);
                Assert.Equal(0, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Ctrl_Right_at_the_end_of_the_document_and_Ctrl_Left_at_its_start_do_nothing()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab\ncd";
                f.Area.CaretOffset = 5;
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(5, f.Area.CaretOffset);
                Assert.Equal("ab\ncd", f.Area.Text);
            },
            () =>
            {
                f.Area.CaretOffset = 0;
                f.Press(Key.CursorLeft.WithCtrl);
                Assert.Equal(0, f.Area.CaretOffset);
                Assert.Equal("ab\ncd", f.Area.Text);
            });
    }

    [Fact]
    public void Shift_Ctrl_Right_selects_to_the_line_end_and_then_across_the_line_break()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\nef gh";
                f.Area.CaretOffset = 3;
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl.WithShift);
                Assert.Equal("cd", f.Area.SelectedText);
                Assert.Equal(5, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl.WithShift);
                Assert.Equal("cd\n", f.Area.SelectedText);
                Assert.Equal(3, f.Area.SelectionStart);
                Assert.Equal(6, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Shift_Ctrl_Left_selects_to_the_line_start_and_then_across_the_line_break()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\nef gh";
                f.Area.CaretOffset = 6;
            },
            () =>
            {
                f.Press(Key.CursorLeft.WithCtrl.WithShift);
                Assert.Equal("\n", f.Area.SelectedText);
                Assert.Equal(5, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorLeft.WithCtrl.WithShift);
                Assert.Equal("cd\n", f.Area.SelectedText);
                Assert.Equal(3, f.Area.SelectionStart);
                Assert.Equal(3, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Ctrl_Right_and_Ctrl_Left_stop_at_the_line_ends_with_CRLF_line_breaks()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\r\nef gh";
                f.Area.CaretOffset = 3;
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(5, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl);
                Assert.Equal(7, f.Area.CaretOffset);
            },
            () =>
            {
                f.Press(Key.CursorLeft.WithCtrl);
                Assert.Equal(5, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Shift_Ctrl_Right_with_CRLF_line_breaks_selects_to_the_line_end_and_then_past_the_break()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "ab cd\r\nef gh";
                f.Area.CaretOffset = 3;
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl.WithShift);
                Assert.Equal("cd", f.Area.SelectedText);
            },
            () =>
            {
                f.Press(Key.CursorRight.WithCtrl.WithShift);
                Assert.Equal("cd\r\n", f.Area.SelectedText);
                Assert.Equal(7, f.Area.CaretOffset);
            });
    }

    [Fact]
    public void Ctrl_Y_redoes_and_Ctrl_R_does_not()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello";
                f.Area.CaretOffset = 5;
                Assert.Empty(f.Area.KeyBindings.GetCommands(Key.R.WithCtrl));
            },
            () =>
            {
                f.Press(Key.Enter);
                Assert.Equal("hello\n", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Z.WithCtrl);
                Assert.Equal("hello", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.R.WithCtrl);
                Assert.Equal("hello", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Y.WithCtrl);
                Assert.Equal("hello\n", f.Area.Text);
            });
    }

    [Fact]
    public void Tab_moves_the_focus_when_TabInserts_is_false()
    {
        using var f = new Fixture();

        f.Run(
            () => f.Area.SetFocus(),
            () =>
            {
                f.Press(Key.Tab);
                Assert.True(f.Other.HasFocus);
                Assert.Equal("", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Tab.WithShift);
                Assert.True(f.Area.HasFocus);
            });
    }

    [Fact]
    public void Tab_moves_the_focus_when_TabInserts_is_false_and_the_area_is_read_only()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.ReadOnly = true;
            },
            () =>
            {
                f.Press(Key.Tab);
                Assert.True(f.Other.HasFocus);
            });
    }

    [Fact]
    public void Tab_inserts_a_tab_when_TabInserts_is_true_and_setting_it_back_restores_the_focus_move()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.TabInserts = true;
            },
            () =>
            {
                f.Press(Key.Tab);
                Assert.Equal("\t", f.Area.Text);
                Assert.True(f.Area.HasFocus);
            },
            () =>
            {
                f.Area.TabInserts = false;
                f.Press(Key.Tab);
                Assert.True(f.Other.HasFocus);
                Assert.Equal("\t", f.Area.Text);
            },
            () =>
            {
                f.Press(Key.Tab.WithShift);
                Assert.True(f.Area.HasFocus);
                f.Area.TabInserts = true;
                f.Press(Key.Tab);
                Assert.Equal("\t\t", f.Area.Text);
            });
    }

    [Fact]
    public void Ctrl_C_with_a_selection_writes_its_OSC_52_and_puts_it_on_the_application_clipboard()
    {
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
                SelectForward(f, 5);
            },
            () =>
            {
                f.Press(Key.C.WithCtrl);
                Assert.Equal(new[] { Osc52.Build("world") }, written);
                Assert.Equal("world", f.Clipboard.GetClipboardData());
                Assert.Equal("hello world", f.Area.Text);
            });
    }

    [Fact]
    public void Ctrl_C_with_no_selection_writes_nothing()
    {
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
            },
            () =>
            {
                f.Press(Key.C.WithCtrl);
                Assert.Empty(written);
            });
    }

    [Fact]
    public void Ctrl_X_with_a_selection_writes_its_OSC_52_and_removes_it()
    {
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
                SelectForward(f, 5);
            },
            () =>
            {
                f.Press(Key.X.WithCtrl);
                Assert.Equal(new[] { Osc52.Build("world") }, written);
                Assert.Equal("hello ", f.Area.Text);
            });
    }

    [Fact]
    public void Invoking_Command_Copy_writes_the_OSC_52_as_the_context_menu_does()
    {
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 0;
                SelectForward(f, 5);
            },
            () =>
            {
                f.Area.InvokeCommand(Command.Copy);
                Assert.Equal(new[] { Osc52.Build("hello") }, written);
            });
    }

    [Fact]
    public void A_kill_writes_the_OSC_52_of_the_clipboard_after_the_kill()
    {
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;
        f.Clipboard.SetClipboardData("old ");

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
            },
            () =>
            {
                f.Area.InvokeCommand(Command.CutToEndOfLine);
                Assert.Equal("hello ", f.Area.Text);
                string clipboard = f.Clipboard.GetClipboardData();
                Assert.Equal(new[] { Osc52.Build(clipboard) }, written);
                Assert.False(string.IsNullOrEmpty(clipboard));
            });
    }

    [Fact]
    public void Ctrl_K_does_nothing_in_a_plain_text_area_and_the_kill_to_the_end_of_the_line_stays_on_its_command()
    {
        // The text area has no key for Ctrl+K: the key changes nothing, and the query editor takes it for its comment. The kill to the end of the
        // line (Command.CutToEndOfLine) is still there for the applications that bind it.
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
            },
            () =>
            {
                f.Press(Key.K.WithCtrl);
                Assert.Equal("hello world", f.Area.Text);
                Assert.Equal(6, f.Area.CaretOffset);
                Assert.Empty(written);
                Assert.Equal(string.Empty, f.Clipboard.GetClipboardData());
                f.Area.InvokeCommand(Command.CutToEndOfLine);
                Assert.Equal("hello ", f.Area.Text);
            });
    }

    [Fact]
    public void Cut_when_read_only_keeps_the_text_and_writes_nothing()
    {
        using var f = new Fixture();
        var written = new List<string>();
        f.Area.WriteRaw = written.Add;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "hello world";
                f.Area.CaretOffset = 6;
                SelectForward(f, 5);
                f.Area.ReadOnly = true;
            },
            () =>
            {
                f.Press(Key.X.WithCtrl);
                Assert.Equal("hello world", f.Area.Text);
                // The editor's cut in a read-only box keeps the text and copies nothing, though it reports that it ran; nothing is sent either.
                Assert.Equal("world", f.Area.SelectedText);
                Assert.Equal(string.Empty, f.Clipboard.GetClipboardData());
                Assert.Empty(written);
            });
    }

    [Fact]
    public void A_copy_over_the_size_limit_raises_CopyTooLarge_and_writes_nothing()
    {
        using var f = new Fixture();
        var written = new List<string>();
        int tooLarge = 0;
        f.Area.WriteRaw = written.Add;
        f.Area.CopyTooLarge += () => tooLarge++;
        string big = new('a', Osc52.MaxBytes + 1);

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = big;
                f.Area.CaretOffset = 0;
                f.Area.SelectRange(0, big.Length);
            },
            () =>
            {
                f.Press(Key.C.WithCtrl);
                Assert.Equal(1, tooLarge);
                Assert.Empty(written);
                Assert.Equal(big, f.Area.Text);
            });
    }

    [Fact]
    public void LoadText_puts_the_caret_at_the_start_with_no_selection()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "old text";
                f.Area.CaretOffset = 0;
                SelectForward(f, 3);
                Assert.True(f.Area.HasSelection);
            },
            () =>
            {
                f.Area.LoadText("first\nsecond");
                Assert.Equal("first\nsecond", f.Area.Text);
                Assert.Equal(0, f.Area.CaretOffset);
                Assert.False(f.Area.HasSelection);
            });
    }

    [Fact]
    public void Undo_after_LoadText_changes_nothing()
    {
        using var f = new Fixture();

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.LoadText("loaded");
            },
            () =>
            {
                f.Press(Key.Z.WithCtrl);
                Assert.Equal("loaded", f.Area.Text);
            });
    }

    [Fact]
    public void LoadText_with_the_same_text_keeps_an_earlier_edit_undoable_and_raises_no_change()
    {
        using var f = new Fixture();
        int changes = 0;

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.LoadText("abc");
                f.Area.CaretOffset = 3;
            },
            () =>
            {
                f.Press(Key.Enter);
                Assert.Equal("abc\n", f.Area.Text);
                f.Area.Document!.TextChanged += (_, _) => changes++;
            },
            () =>
            {
                f.Area.LoadText("abc\n");
                Assert.Equal("abc\n", f.Area.Text);
                Assert.Equal(0, changes);
                Assert.Equal(0, f.Area.CaretOffset);
                f.Press(Key.Z.WithCtrl);
                Assert.Equal("abc", f.Area.Text);
            });
    }

    [Fact]
    public void LoadText_scrolls_the_view_to_the_top_left()
    {
        using var f = new Fixture();
        string tall = string.Join("\n", Enumerable.Range(1, 20).Select(line => $"line {line} " + new string('x', 100)));

        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.LoadText(tall);
                f.Area.CaretOffset = tall.Length;
                Assert.True(f.Area.Viewport.Y > 0);
                Assert.True(f.Area.Viewport.X > 0);
            },
            () =>
            {
                f.Area.LoadText(tall.Replace("line 1 ", "line 1, "));
                Assert.Equal(0, f.Area.CaretOffset);
                Assert.Equal(0, f.Area.Viewport.Y);
                Assert.Equal(0, f.Area.Viewport.X);
            });
    }

    [Fact]
    public void LoadText_rejects_null()
    {
        var area = new TextArea();

        Assert.Throws<ArgumentNullException>(() => area.LoadText(null!));
    }

    [Fact]
    public void The_caret_row_is_marked_in_the_last_gutter_column_with_line_numbers_and_the_text_does_not_move()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(() =>
        {
            f.Area.SetFocus();
            f.Area.Text = "one\ntwo\nthree";
            f.Area.GutterOptions = GutterOptions.LineNumbers;
            f.Area.CaretOffset = 4;
        });

        TerminalScreen screen = screens[^1];
        int row = screen.RowOf("two");
        Assert.Equal([(row, 1)], MarksOf(screen));
        Assert.Equal("2▌two", screen.Text(row));
    }

    [Fact]
    public void The_caret_row_is_marked_in_the_blank_column_of_the_fold_gutter_with_folding()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(() =>
        {
            f.Area.SetFocus();
            f.Area.Text = "head\nbody\nend";
            AddFold(f.Area, folded: true);
            f.Area.GutterOptions = GutterOptions.Folding;
            f.Area.CaretOffset = 0;
        });

        TerminalScreen screen = screens[^1];
        int row = screen.RowOf("head");
        Assert.Equal([(row, f.Area.Padding.Thickness.Left - 1)], MarksOf(screen));
        Assert.StartsWith("▸▌head", screen.Text(row), StringComparison.Ordinal);
    }

    [Fact]
    public void The_caret_row_is_marked_after_the_number_with_line_numbers_and_folding_together()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(() =>
        {
            f.Area.SetFocus();
            f.Area.Text = "head\nbody\nend";
            AddFold(f.Area, folded: false);
            f.Area.GutterOptions = GutterOptions.LineNumbers | GutterOptions.Folding;
            f.Area.CaretOffset = f.Area.Text.Length;
        });

        // Four columns of gutter: the number and its gap, then the fold's two columns. The mark is the number's gap. The last
        // line is inside the fold, so its fold column is the continuation bar.
        TerminalScreen screen = screens[^1];
        int row = screen.RowOf("end");
        Assert.Equal(4, f.Area.Padding.Thickness.Left);
        Assert.Equal([(row, 1)], MarksOf(screen));
        Assert.Equal("3▌│ end", screen.Text(row));
    }

    [Fact]
    public void Without_a_gutter_no_row_is_marked_and_the_text_is_not_moved()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(() =>
        {
            f.Area.SetFocus();
            f.Area.Text = "one\ntwo";
            f.Area.CaretOffset = 4;
        });

        TerminalScreen screen = screens[^1];
        Assert.Empty(MarksOf(screen));
        Assert.Equal("one", screen.Text(0));
        Assert.Equal("two", screen.Text(1));
    }

    [Fact]
    public void The_mark_moves_with_the_caret_and_only_one_row_is_marked()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "one\ntwo\nthree";
                f.Area.GutterOptions = GutterOptions.LineNumbers;
                f.Area.CaretOffset = 0;
            },
            () => f.Press(Key.CursorDown));

        TerminalScreen screen = screens[^1];
        Assert.Equal([(screen.RowOf("two"), 1)], MarksOf(screen));
    }

    [Fact]
    public void The_mark_follows_a_scroll_of_the_rows_and_leaves_none_behind()
    {
        using var f = new Fixture();
        string text = string.Join("\n", Enumerable.Range(1, 10).Select(n => $"line {n}"));
        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = text;
                f.Area.GutterOptions = GutterOptions.LineNumbers;
                f.Area.CaretOffset = text.IndexOf("line 3", StringComparison.Ordinal);
            },
            () => f.Area.ScrollRow(-1));

        // Ten lines make two digits, so the gutter is three columns and the mark is its last.
        int column = f.Area.Padding.Thickness.Left - 1;
        // The view is scrolled up one row, so the caret's line moves down one row and its mark with it.
        TerminalScreen before = screens[^2];
        TerminalScreen after = screens[^1];
        Assert.Equal([(before.RowOf("line 3"), column)], MarksOf(before));
        Assert.Equal([(after.RowOf("line 3"), column)], MarksOf(after));
        Assert.Equal(before.RowOf("line 3") + 1, after.RowOf("line 3"));
    }

    [Fact]
    public void A_caret_scrolled_out_of_the_rows_leaves_no_mark()
    {
        using var f = new Fixture();
        string text = string.Join("\n", Enumerable.Range(1, 10).Select(n => $"line {n}"));
        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = text;
                f.Area.GutterOptions = GutterOptions.LineNumbers;
                f.Area.CaretOffset = text.IndexOf("line 10", StringComparison.Ordinal);
            },
            () => f.Area.Viewport = f.Area.Viewport with { Y = 0 });

        Assert.NotEmpty(MarksOf(screens[^2]));
        Assert.Empty(MarksOf(screens[^1]));
    }

    [Fact]
    public void The_mark_is_on_the_wrapped_row_the_caret_is_on()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(() =>
        {
            f.Area.SetFocus();
            f.Area.WordWrap = true;
            f.Area.Text = "line " + new string('x', 150) + "\nend";
            f.Area.GutterOptions = GutterOptions.LineNumbers;
            f.Area.CaretOffset = 70;
        });

        // The wrap breaks after "line ", so the first row holds only that word, and offset 70 is on the third row.
        TerminalScreen screen = screens[^1];
        int first = screen.RowOf("line");
        Assert.Equal([(first + 2, 1)], MarksOf(screen));
    }

    [Fact]
    public void The_mark_follows_the_gutter_when_it_widens_from_nine_lines_to_ten()
    {
        using var f = new Fixture();
        string text = string.Join("\n", Enumerable.Range(1, 9).Select(n => $"l{n}"));
        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = text;
                f.Area.GutterOptions = GutterOptions.LineNumbers;
                f.Area.CaretOffset = text.Length;
            },
            () => f.Press(Key.Enter));

        TerminalScreen nine = screens[^2];
        Assert.Equal([(nine.RowOf("l9"), 1)], MarksOf(nine));

        TerminalScreen ten = screens[^1];
        Assert.Equal(3, f.Area.Padding.Thickness.Left);
        Assert.Equal([(ten.RowOf("10"), 2)], MarksOf(ten));
        Assert.Equal("10▌", ten.Text(ten.RowOf("10")));
    }

    [Fact]
    public void Turning_the_gutter_off_and_on_removes_and_restores_the_mark()
    {
        using var f = new Fixture();
        List<TerminalScreen> screens = f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "one\ntwo";
                f.Area.GutterOptions = GutterOptions.LineNumbers;
                f.Area.CaretOffset = 0;
            },
            () => f.Area.GutterOptions = GutterOptions.None,
            () => f.Area.GutterOptions = GutterOptions.LineNumbers);

        Assert.Equal([(0, 1)], MarksOf(screens[1]));
        Assert.Empty(MarksOf(screens[2]));
        Assert.Equal("one", screens[2].Text(0));
        Assert.Equal([(0, 1)], MarksOf(screens[3]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_click_on_the_gutter_selects_the_line_in_the_numbers_and_in_the_marked_column(int column)
    {
        using var f = new Fixture();
        // The press and release go through the application's mouse routing, inside a step, while the window is laid out and drawn.
        var point = new System.Drawing.Point(column, 2);
        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "one\ntwo\nthree";
                f.Area.GutterOptions = GutterOptions.LineNumbers;
                f.Area.CaretOffset = 0;
            },
            () =>
            {
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = point });
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = point });
            },
            () => Assert.Equal("three", f.Area.SelectedText));
    }

    [Fact]
    public void A_click_on_the_marked_fold_column_still_toggles_the_fold()
    {
        using var f = new Fixture();
        FoldingManager? manager = null;
        // The fold column of the heading is row 0, and the mark's column is its second, the fold's blank column.
        var point = new System.Drawing.Point(1, 0);
        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "head\nbody\nend";
                manager = AddFold(f.Area, folded: false);
                f.Area.GutterOptions = GutterOptions.Folding;
                f.Area.CaretOffset = 0;
            },
            () =>
            {
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = point });
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = point });
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            },
            () => Assert.Contains(manager!.AllFoldings, fold => fold.IsFolded));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void With_numbers_and_folds_a_click_on_the_marked_column_selects_the_line_and_the_fold_columns_toggle_the_fold(int column, bool folds)
    {
        using var f = new Fixture();
        FoldingManager? manager = null;
        var point = new System.Drawing.Point(column, 0);
        f.Run(
            () =>
            {
                f.Area.SetFocus();
                f.Area.Text = "head\nbody\nend";
                manager = AddFold(f.Area, folded: false);
                f.Area.GutterOptions = GutterOptions.LineNumbers | GutterOptions.Folding;
                f.Area.CaretOffset = 0;
            },
            () =>
            {
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonPressed, ScreenPosition = point });
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = point });
                f.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            },
            () =>
            {
                Assert.Equal(folds, manager!.AllFoldings.Any(fold => fold.IsFolded));
                Assert.Equal(!folds, f.Area.SelectedText.StartsWith("head", StringComparison.Ordinal));
            });
    }

    /// <summary>The cells of the caret mark on a screen, as row and column: each cell that the glyph of <see cref="CurrentLineMark"/> is drawn in.</summary>
    private static List<(int Row, int Column)> MarksOf(TerminalScreen screen)
    {
        string glyph = CurrentLineMark.Glyph.ToString();
        var marks = new List<(int Row, int Column)>();
        for (int row = 0; row < screen.Cells.Count; row++)
        {
            for (int column = 0; column < screen.Cells[row].Length; column++)
            {
                if (screen.Cells[row][column].Grapheme == glyph)
                {
                    marks.Add((row, column));
                }
            }
        }

        return marks;
    }

    /// <summary>
    /// Makes the lines after the first one of an area a fold of the first line, as a heading's section is, and returns its folding manager, with
    /// the fold folded or not.
    /// </summary>
    private static FoldingManager AddFold(TextArea area, bool folded)
    {
        area.AutomaticFolding = false;
        var manager = new FoldingManager(area.Document!);
        area.FoldingManager = manager;
        int firstLineEnd = area.Text.IndexOf('\n', StringComparison.Ordinal);
        manager.UpdateFoldings([new NewFolding(firstLineEnd, area.Text.Length)], -1);
        foreach (var fold in manager.AllFoldings)
        {
            fold.IsFolded = folded;
        }

        return manager;
    }

    /// <summary>Extends the selection forward by a number of characters, with the editor's own Shift+Right.</summary>
    private static void SelectForward(Fixture f, int characters)
    {
        for (int i = 0; i < characters; i++)
        {
            f.Press(Key.CursorRight.WithShift);
        }
    }

    /// <summary>
    /// A window with the text area and a button after it, in the ANSI driver, with a fake clipboard. The application is disposed with the
    /// fixture.
    /// </summary>
    private sealed class Fixture : IDisposable
    {
        private const int Width = 60;
        private const int Height = 6;

        private readonly IApplication _app;
        private readonly Window _window;

        public Fixture()
        {
            Clipboard = new FakeClipboard();
            _app = Application.Create();
            _app.Init("ansi");
            _app.Driver!.SetScreenSize(Width, Height);
            _app.Driver.Clipboard = Clipboard;

            Area = new TextArea { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(1) };
            Other = new Button { X = 0, Y = Height - 1, Text = "Other" };
            _window = new Window { X = 0, Y = 0, Width = Width, Height = Height, BorderStyle = LineStyle.None };
            _window.Add(Area, Other);
        }

        /// <summary>The application the window runs in. Pastes go through it.</summary>
        public IApplication App => _app;

        /// <summary>The clipboard the application reads for Ctrl+V.</summary>
        public FakeClipboard Clipboard { get; }

        /// <summary>The text area under test, the first focusable view.</summary>
        public TextArea Area { get; }

        /// <summary>The button after the text area, which takes the focus when Tab moves it.</summary>
        public Button Other { get; }

        /// <summary>Sends a key to the application's keyboard, which routes it to the focused view and the application's bindings.</summary>
        public void Press(Key key) => _app.Keyboard.RaiseKeyDownEvent(key);

        /// <summary>Runs the window with the steps, and returns the screens captured by the harness.</summary>
        public List<TerminalScreen> Run(params Action[] steps) => TerminalHarness.RunWindow(_app, _window, Width, Height, steps);

        public void Dispose() => _app.Dispose();
    }

    /// <summary>An in-memory clipboard, so the tests set the clipboard text they paste.</summary>
    private sealed class FakeClipboard : ClipboardBase
    {
        private string _text = string.Empty;

        public override bool IsSupported => true;

        protected override string GetClipboardDataImpl() => _text;

        protected override void SetClipboardDataImpl(string text) => _text = text;
    }
}
