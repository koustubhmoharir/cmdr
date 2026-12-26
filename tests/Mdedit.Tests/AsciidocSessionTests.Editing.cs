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

    [Fact]
    public void Expansions_are_atomic_and_includes_are_protected()
    {
        Assert.Equal(":name: Alice\n\nHello !\n", Edit(":name: Alice\n\nHello ¦{name}!\n", Key.Delete));
        Assert.Equal(":name: Alice\n\nHello {name}x!\n", Edit(":name: Alice\n\nHello ¦{name}!\n", Key.CursorRight, Key.X));
        Assert.Equal("See .\n", Edit("See ¦<<last>>.\n", Key.Delete));
        Assert.Equal("----\ninclude::tree.txt[]\n----\n", Edit("----\n¦include::tree.txt[]\n----\n", Key.X));
    }
}
