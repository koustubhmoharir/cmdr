using Mdedit.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class AsciidocSessionTests
{
    private static string Edit(string text, params Key[] keys)
    {
        int at = text.IndexOf('¦');
        string? result = null;
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                Assert.False(window.InReadMode);
                Assert.False(window.InEditMode);
                window.View.PlaceCaret(at, null);
                foreach (var key in keys) window.App!.Keyboard.RaiseKeyDownEvent(new Key(key));
                result = window.Editor.Buffer.Text;
            },
        ], text: text.Remove(at, 1));
        return result!;
    }

    [Theory]
    [InlineData("== ¦T", "¦T", "qT")]
    [InlineData("one\n\n== ¦T\n\ntwo", "one\n\n¦T\n\ntwo", "one\n\nqT\n\ntwo")]
    [InlineData("== ¦T\ntwo", "¦T\n\ntwo", "qT\n\ntwo")]
    [InlineData("=== ¦* x", "{empty}¦* x", "{empty}q* x")]
    [InlineData("= ¦T\n:a: b", "¦T\n\n:a: b", "qT\n\n:a: b")]
    [InlineData("== ¦*bold*", "¦*bold*", "q**bold**")]
    [InlineData("== *¦bold*", "¦*bold*", "q**bold**")]
    [InlineData("* ¦*bold*", "¦*bold*", "q**bold**")]
    [InlineData("* *¦bold*", "¦*bold*", "q**bold**")]
    [InlineData("* a\n** *¦b*", "* a\n* ¦*b*", "* a\n* q**b**")]
    public void Backspace_at_the_start_of_a_marked_block_takes_its_marker(string marked, string expected, string typed)
    {
        Assert.Equal(expected.Replace("¦", ""), Edit(marked, Key.Backspace));
        Assert.Equal(typed, Edit(marked, Key.Backspace, Key.Q));
        Assert.Equal(marked.Replace("¦", ""), Edit(marked, Key.Backspace, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("== ¦T", "Delete", "== {empty}")]
    [InlineData("== T¦", "Backspace", "== {empty}")]
    [InlineData("a\n\n== ¦T\n\nb", "Delete", "a\n\n== {empty}\n\nb")]
    public void A_heading_that_loses_its_text_stays_one(string marked, string key, string emptied)
    {
        Key delete = key == "Delete" ? Key.Delete : Key.Backspace;
        Assert.Equal(emptied, Edit(marked, delete));
        Assert.Equal(emptied.Replace("{empty}", "q"), Edit(marked, delete, Key.Q));
        Assert.Equal(emptied.Replace("== {empty}", "q"), Edit(marked, delete, Key.Backspace, Key.Q));
    }

    [Theory]
    [InlineData("* [ ] ¦t", "* [ ] xt")]
    [InlineData("* a\n* [ ] ¦t", "* ax\n* [ ] t")]
    public void A_task_box_takes_no_caret(string marked, string left) =>
        Assert.Equal(left, Edit(marked, Key.CursorLeft, Key.X));

    [Fact]
    public void A_task_box_cannot_be_selected_from_the_text() =>
        Assert.Equal("* [ ] xt", Edit("* [ ] ¦t", Key.CursorLeft.WithShift, Key.X));

    [Theory]
    [InlineData("*n*¦t", "\\*n*")]
    [InlineData("`c`¦ x", "``c``x")]
    public void Deleting_keeps_literal_marks_and_formats(string marked, string expected) =>
        Assert.Equal(expected, Edit(marked, Key.Delete));

    // The break goes before the escape, and no empty line is made up for the caret there.
    [Fact]
    public void A_break_before_an_escape_leaves_the_caret_in_front_of_the_text() =>
        Assert.Equal("` \n\nq\\*n* i", Edit("` ¦\\*n* i", Key.Enter, Key.Q));

    [Fact]
    public void A_title_is_kept_where_its_header_would_become_text() =>
        Assert.Equal("= T\nJo Doe\n:a: b", Edit("= ¦T\nJo Doe\n:a: b", Key.Backspace));

    [Theory]
    [InlineData("a *¦bold*", "a  x**bold**")]
    [InlineData("*¦b*", "{empty} x**b**")]
    public void A_space_at_the_start_of_formatted_text_goes_outside_its_marks(string marked, string expected) =>
        Assert.Equal(expected, Edit(marked, Key.Space, Key.X));

    [Fact]
    public void Enter_over_a_selection_beside_a_placeholder_leaves_the_caret_in_the_text() =>
        Assert.Equal("[\n\nqx", Edit("[¦ x", Key.Enter, Key.CursorRight.WithShift, Key.Enter, new Key('q')));

    [Fact]
    public void Shift_Enter_on_an_empty_item_is_Enter()
    {
        const string marked = "* {empty}¦\n* t";
        Assert.Equal(Edit(marked, Key.Enter, Key.X), Edit(marked, Key.Enter.WithShift, Key.X));
    }

    [Theory]
    [InlineData("----¦\ncode\n----", "x")]
    [InlineData("----¦\ncode\n----", "Delete")]
    public void Markup_that_an_edit_would_break_is_left_alone(string marked, string key) =>
        Assert.Equal(marked.Replace("¦", ""), Edit(marked, Key.CursorLeft, key == "x" ? Key.X : Key.Delete));

    [Fact]
    public void The_caret_does_not_go_before_a_task_box() =>
        Assert.Equal("* [ ] {empty}", Edit("* [ ] ¦t", Key.CursorLeft, Key.Delete));

    [Fact]
    public void Typing_and_deleting_use_the_visible_characters()
    {
        Assert.Equal("one xy two\n", Edit("one ¦two\n", Key.X, Key.Y, Key.Space));
        Assert.Equal("one *ax* two\n", Edit("one *a¦* two\n", Key.CursorLeft, Key.X));
        Assert.Equal("one **a**x two\n", Edit("one *a¦* two\n", Key.X));
        Assert.Equal("one  two\n", Edit("one *a¦* two\n", Key.Backspace));
        Assert.Equal("one \n", Edit("one *two¦*\n", Key.W.WithCtrl));
    }

    [Fact]
    public void Automatic_formatting_undo_preserves_literal_markup()
    {
        Key[] keys = "*word*".Select(c => new Key(c)).ToArray();
        Assert.Equal("one *word*\n", Edit("one ¦\n", keys));
        Assert.Equal("one \\*word*\n", Edit("one ¦\n", [.. keys, Key.Z.WithCtrl]));
        Assert.Equal("one *word\n", Edit("one ¦\n", [.. keys, Key.Z.WithCtrl, Key.Z.WithCtrl]));
        Assert.Equal("one *word*\n", Edit("one ¦\n", [.. keys, Key.Z.WithCtrl, Key.Y.WithCtrl]));
    }

    [Fact]
    public void Typing_style_is_applied_to_new_text()
    {
        Assert.Equal("one *xy*\n", Edit("one ¦\n", Key.B.WithCtrl, Key.X, Key.Y));
        Assert.Equal("one _x_\n", Edit("one ¦\n", Key.I.WithCtrl, Key.X));
    }

    [Fact]
    public void EmptyParagraph_before_a_heading_keeps_its_source_position()
    {
        const string text = "*Comment:*\n\n== Next\n\n*Workbook:*\n";
        int row = 0;
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                window.App!.Keyboard.RaiseKeyDownEvent(Key.End);
                row = window.View.CursorScreenPosition.Y;
                window.NewKeyDownEvent(Key.Enter);
            },
            () =>
            {
                Assert.Equal(row + 2, window.View.CursorScreenPosition.Y);
                window.NewKeyDownEvent(Key.Backspace);
                Assert.Equal(text, window.Editor.Buffer.Text);
                Assert.Equal("*Comment:*".Length, window.View.InsertionOffset);
            },
        ], text: text);
    }

    [Fact]
    public void Empty_paragraph_and_hard_break_at_end_accept_text()
    {
        Assert.Equal("*Comment:*\n\nx\n\n== Next\n", Edit("*¦Comment:*\n\n== Next\n", Key.End, Key.Enter, Key.X));
        Assert.Equal("*Comment:* +\nx\n\n== Next\n", Edit("*¦Comment:*\n\n== Next\n", Key.End, Key.Enter.WithShift, Key.X));
    }

    [Fact]
    public void Structural_keys_use_asciidoc_markers()
    {
        Assert.Equal("* one\n* x\n", Edit("* one¦\n", Key.Enter, Key.X));
        Assert.Equal("* one\n** two\n", Edit("* one\n* ¦two\n", Key.Tab));
        Assert.Equal("one +\ntwo\n", Edit("one¦two\n", Key.Enter.WithShift));
        Assert.Equal("one\n\nx\n", Edit("one¦\n", Key.Enter, Key.X));
    }

    [Theory]
    [InlineData("¦\n", " j¦", "{empty} j\n")]
    [InlineData("one\n\n¦\n", " j", "one\n\n{empty} j\n")]
    [InlineData("¦one\n", " ", "{empty} one\n")]
    [InlineData("¦one\r\n", " x", "{empty} xone\r\n")]
    public void A_typed_leading_space_stays_a_space_of_a_paragraph(string source, string typed, string expected)
    {
        Key[] keys = typed.TrimEnd('¦').Select(c => c == ' ' ? Key.Space : new Key(c)).ToArray();
        Assert.Equal(expected, Edit(source, keys));
    }

    [Theory]
    [InlineData("¦\n", "{empty}j\n")]
    [InlineData("¦one\n", "{empty}jone\n")]
    public void Deleting_the_typed_space_drops_its_protection(string source, string before)
    {
        string expected = before.Replace("{empty}", "");
        Assert.Equal(expected, Edit(source, Key.Space, Key.J, Key.CursorLeft, Key.Backspace));
        Assert.Equal(expected.Replace("j", ""), Edit(source, Key.Space, Key.Backspace));
    }

    [Fact]
    public void A_pasted_leading_space_stays_source()
    {
        Run((app, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () => window.App!.RaisePasteEvent(" j"),
            () => Assert.Equal(" j", window.Editor.Buffer.Text),
        ], text: "");
    }

    [Theory]
    [InlineData("one two\n", 3, 2, "one\n\nwo\n")]
    [InlineData("one x* two\n", 4, 1, "one \n\n{empty}* two\n")]
    [InlineData("a *bold* b\n", 4, 2, "a *b*\n\n*d* b\n")]
    [InlineData("== Title\n", 5, 2, "== Ti\n\n== e\n")]
    [InlineData("* one two\r\n", 5, 2, "* one\r\n* wo\r\n")]
    [InlineData("gone\n\nnext\n", 0, 4, "\n\nnext\n")]
    public void Enter_over_a_selection_removes_it_as_one_step(string source, int from, int length, string expected)
    {
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                window.View.PlaceCaret(from + length, from);
                window.NewKeyDownEvent(Key.Enter);
                Assert.Equal(expected, window.Editor.Buffer.Text);
                window.NewKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(source, window.Editor.Buffer.Text);
            },
        ], text: source);
    }

    [Theory]
    [InlineData("* one¦\n* two\n", "* one +\nx\n* two\n")]
    [InlineData("* one¦\r\n* two\r\n", "* one +\r\nx\r\n* two\r\n")]
    [InlineData("____\none¦\n____\n", "____\none +\nx\n____\n")]
    [InlineData("one¦\n\ntwo\n", "one +\nx\n\ntwo\n")]
    public void ShiftEnter_at_the_end_keeps_what_follows(string source, string expected)
    {
        string original = source.Replace("¦", "");
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                window.View.PlaceCaret(source.IndexOf('¦'), null);
                int row = window.View.CursorScreenPosition.Y;
                window.NewKeyDownEvent(Key.Enter.WithShift);
                Assert.Equal(row + 1, window.View.CursorScreenPosition.Y);
                int column = window.View.CursorScreenPosition.X;
                window.NewKeyDownEvent(Key.X);
                Assert.Equal(column + 1, window.View.CursorScreenPosition.X);
                Assert.Equal(expected, window.Editor.Buffer.Text);
                window.NewKeyDownEvent(Key.Z.WithCtrl);
                window.NewKeyDownEvent(Key.Z.WithCtrl);
                Assert.Equal(original, window.Editor.Buffer.Text);
                Assert.Equal(source.IndexOf('¦'), window.View.InsertionOffset);
            },
        ], text: original);
    }

    [Theory]
    [InlineData("* one¦\n* two\n")]
    public void Backspace_after_ShiftEnter_removes_the_break(string source)
    {
        string original = source.Replace("¦", "");
        Assert.Equal(original, Edit(source, Key.Enter.WithShift, Key.Backspace));
    }

    [Fact]
    public void Expansions_are_atomic_and_includes_are_protected()
    {
        Assert.Equal(":name: Alice\n\nHello !\n", Edit(":name: Alice\n\nHello ¦{name}!\n", Key.Delete));
        Assert.Equal(":name: Alice\n\nHello {name}x!\n", Edit(":name: Alice\n\nHello ¦{name}!\n", Key.CursorRight, Key.X));
        Assert.Equal("See .\n", Edit("See ¦<<last>>.\n", Key.Delete));
        Assert.Equal("----\ninclude::tree.txt[]\n----\n", Edit("----\n¦include::tree.txt[]\n----\n", Key.X));
    }

    public static TheoryData<string, Key[], string> EmptyItems => new()
    {
        { "* one¦\n", [Key.Enter], "* one\n* {empty}\n" },
        { "* one¦\n", [Key.Enter, Key.X], "* one\n* x\n" },
        { "* one¦\n", [Key.Enter, Key.X, Key.Backspace], "* one\n* {empty}\n" },
        { "* one¦\n", [Key.Enter, Key.Enter, Key.X], "* one\n\nx\n" },
        { "* one¦\n", [Key.Enter, Key.Backspace, Key.X], "* onex\n" },
        { "* one¦\n* two\n", [Key.Enter, Key.Enter, Key.X], "* one\n\nx\n\n* two\n" },
        { "* one¦\n", [Key.Enter, Key.Space, Key.X], "* one\n* {empty} x\n" },
        { "* one¦\n", [Key.Enter, Key.Z.WithCtrl], "* one\n" },
        { "* one¦\n", [Key.Enter, Key.Z.WithCtrl, Key.Y.WithCtrl, Key.X], "* one\n* x\n" },
        { "* {empty}¦\n", [Key.X], "* x\n" },
        { "* {empty}¦\n* two\n", [Key.Delete, Key.X], "* xtwo\n" },
        { "* one\n* ¦\n", [Key.X], "* one\n* x\n" },
        { "* one¦ two\n", [Key.Enter.WithShift, Key.Backspace, Key.X], "* onextwo\n" },
    };

    [Theory]
    [MemberData(nameof(EmptyItems))]
    public void An_empty_item_is_written_and_edited(string source, Key[] keys, string expected) =>
        Assert.Equal(expected, Edit(source, keys));

    [Theory]
    [InlineData("o¦ +\n\n\na\n", "oz +\n\n\na\n")]
    [InlineData("o¦\\\n\n\na\n", "oz\\\n\n\na\n")]
    public void Typing_before_a_hard_break_at_the_end_of_a_paragraph_stays_there(string source, string expected) =>
        Assert.Equal(expected, Edit(source, Key.Z));

    [Theory]
    [InlineData("* one\n* ¦two\n* three\n", "* one\n\nxtwo\n\n* three\n")]
    [InlineData("* one\r\n* ¦two\r\n", "* one\r\n\r\nxtwo\r\n")]
    public void Backspace_at_the_start_of_an_item_makes_a_paragraph_and_undoes(string source, string expected)
    {
        Assert.Equal(expected, Edit(source, Key.Backspace, Key.X));
        Assert.Equal(source.Replace("¦", "x"), Edit(source, Key.Backspace, Key.Z.WithCtrl, Key.X));
    }

    [Theory]
    [InlineData("* a\n* b\n* x¦\n\nAfter.\n", "* a\n* b\n* y\n\nAfter.\n")]
    [InlineData("* a\n* x¦\n* b\n", "* a\n* y\n* b\n")]
    [InlineData("* a\n* *x¦*\n\n== H\n", "* a\n* y\n\n== H\n")]
    public void Deleting_the_last_character_of_an_item_leaves_it_to_type_in(string source, string expected) =>
        Assert.Equal(expected, Edit(source, Key.Backspace, Key.CursorLeft, Key.CursorRight, Key.Y));
}
