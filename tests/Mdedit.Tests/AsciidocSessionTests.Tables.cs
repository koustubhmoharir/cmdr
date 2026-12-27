using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

public sealed partial class AsciidocSessionTests
{
    [Fact]
    public void Move_an_ordinary_row_and_undo()
    {
        const string table = "|===\n| one | two\n| three | four\n|===\n";
        string marked = table.Replace("one", "o¦ne");
        Assert.Equal("|===\n| three | four\n| one | two\n|===\n", Edit(marked, Key.CursorDown.WithAlt));
        Assert.Equal(table, Edit(marked, Key.CursorDown.WithAlt, Key.Z.WithCtrl));
    }

    [Fact]
    public void Compact_cells_preserve_their_delimiters()
    {
        Assert.Equal("[cols=\"1,1\"]\n|===\n|axc|b\n|===\n",
            Edit("[cols=\"1,1\"]\n|===\n|a¦c|b\n|===\n", Key.X));
    }

    [Fact]
    public void Ordinary_table_cell_typing_and_enter_append_an_asciidoc_row()
    {
        const string table = "|===\n| one | two\n|===\n";
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () => window.View.PlaceCaret(table.IndexOf("one", StringComparison.Ordinal) + 1, null),
            () => window.NewKeyDownEvent(Key.X),
            () => Assert.Equal("|===\n| oxne | two\n|===\n", window.Editor.Buffer.Text),
            () => window.NewKeyDownEvent(Key.Enter),
            () => Assert.Contains("| |\n|===", window.Editor.Buffer.Text),
        ], text: table);
    }

    [Theory]
    [InlineData("x\n", "|===\n|ax |b\n|===\n")]
    [InlineData("x\r\n", "|===\n|ax |b\n|===\n")]
    [InlineData("x|\n", "|===\n|ax\\| |b\n|===\n")]
    [InlineData("x\ny", "|===\n|a|b\n|===\n")]
    [InlineData("x\n\n", "|===\n|a|b\n|===\n")]
    public void Pasting_into_a_cell_takes_one_line_or_nothing(string pasted, string expected)
    {
        const string table = "|===\n|a|b\n|===\n";
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () => window.View.PlaceCaret(table.IndexOf('a') + 1, null),
            () => window.App!.RaisePasteEvent(pasted),
            () => Assert.Equal(expected, window.Editor.Buffer.Text),
            () => window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.Z.WithCtrl)),
            () =>
            {
                Assert.Equal(table, window.Editor.Buffer.Text);
                Assert.Equal(table.IndexOf('a') + 1, window.View.InsertionOffset);
            },
        ], text: table);
    }

    [Theory]
    [InlineData("|===\n|a |b¦\n|===\n")]
    [InlineData("|===\n|a |b¦\n|===\nf")]
    [InlineData(".a |=== b\n[cols=2]\n|===\n|a |b¦\n|===\n")]
    [InlineData(",===\na,b¦\n,===\n")]
    [InlineData("[cols=2]\n:===\na:b¦\n:===\n")]
    [InlineData("!===\n!a !b¦\n!===\n")]
    public void Edits_past_the_last_border_of_a_row_are_refused(string marked)
    {
        string source = marked.Replace("¦", "");
        foreach (string edit in new[] { "x", "Space", "paste", "Enter", "Shift+Enter", "Backspace", "Delete", "Ctrl+Backspace", "Ctrl+Delete" })
        {
            Run((_, window, _) =>
            [
                () => window.NewKeyDownEvent(Key.E),
                () =>
                {
                    window.View.PlaceCaret(marked.IndexOf('¦'), null);
                    window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.End));
                    if (edit == "paste") window.App!.RaisePasteEvent("p");
                    else window.App!.Keyboard.RaiseKeyDownEvent(new Key(edit switch
                    {
                        "x" => Key.X, "Space" => Key.Space, "Enter" => Key.Enter, "Shift+Enter" => Key.Enter.WithShift,
                        "Backspace" => Key.Backspace, "Delete" => Key.Delete, "Ctrl+Backspace" => Key.Backspace.WithCtrl,
                        _ => Key.Delete.WithCtrl,
                    }));
                },
                () => Assert.Equal(source, window.Editor.Buffer.Text),
            ], screen => Assert.Contains("Can't type here", screen), source);
        }
    }

    [Fact]
    public void Typing_in_a_row_added_by_Enter_shows_in_its_cells()
    {
        const string table = "|===\n|a |b\n\n|c¦ |d\n|===\n";
        Assert.Equal("|===\n|a |b\n\n|c |d\n| xy¦ |\n|===\n", Marked(table, Key.Enter, Key.X, Key.Y));
        Assert.Equal("|===\n|a |b\n\n|c |d\n| xy |z¦\n|===\n", Marked(table, Key.Enter, Key.X, Key.Y, Key.Tab, Key.Z));
        Assert.Equal("|===\n|a |b\n\n|c |d\n| x¦ |\n|===\n", Marked(table, Key.Enter, Key.X, Key.Y, Key.Z.WithCtrl, Key.Y.WithCtrl, Key.Backspace));
        Assert.Equal("|===\n|a |b\n\n|c |d\n| ¦|\n|===\n", Marked(table, Key.Enter, Key.X, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("|===\n|a¦|b\n|===\n", "|===\n|ax¦ |b\n|===\n")]
    [InlineData("|===\n| a¦|b\n|===\n", "|===\n| ax¦ |b\n|===\n")]
    [InlineData("|===\n|a¦ |b\n|===\n", "|===\n|ax¦ |b\n|===\n")]
    public void Typing_at_the_end_of_a_cell_keeps_it_apart_from_the_next_delimiter(string before, string after)
    {
        Assert.Equal(after, Marked(before, Key.X));
        Assert.Equal(before, Marked(before, Key.X, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("|===\n| ab¦|c\n|===\n", "|===\n| a¦ |c\n|===\n")]
    [InlineData("|===\n|a¦|c\n|===\n", "|===\n|¦|c\n|===\n")]
    public void Deleting_the_end_of_a_cell_keeps_it_apart_from_the_next_delimiter(string before, string after)
    {
        Assert.Equal(after, Marked(before, Key.Backspace));
        Assert.Equal(before, Marked(before, Key.Backspace, Key.Z.WithCtrl));
    }

    [Theory]
    [InlineData("c", "|===\n|ab |d\n|===\n")]
    [InlineData("bc", "|===\n|a |d\n|===\n")]
    public void Cutting_the_end_of_a_cell_keeps_it_apart_from_the_next_delimiter(string selected, string after)
    {
        const string table = "|===\n|abc|d\n|===\n";
        var written = new List<string>();
        int start = table.IndexOf(selected, StringComparison.Ordinal);
        int caret = 0;
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                window.WriteRaw = written.Add;
                window.View.SelectRange(new SourceRange(start, start + selected.Length));
                caret = window.View.InsertionOffset;
            },
            () => window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.X.WithCtrl)),
            () =>
            {
                Assert.Equal(new[] { Osc52.Build(selected) }, written);
                Assert.Equal(after, window.Editor.Buffer.Text);
            },
            () => window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.Z.WithCtrl)),
            () =>
            {
                Assert.Equal(table, window.Editor.Buffer.Text);
                Assert.Equal(caret, window.View.InsertionOffset);
            },
        ], text: table);
    }

    [Fact]
    public void Committing_the_cell_field_keeps_the_cell_apart_from_the_next_delimiter()
    {
        const string table = "|===\n| |b\n|===\n";
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () => window.View.PlaceCaret(table.IndexOf("|b", StringComparison.Ordinal), null),
            () => window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.F2)),
            () => window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.X)),
            () => window.App!.Keyboard.RaiseKeyDownEvent(new Key(Key.Enter)),
            () => Assert.Equal("|===\n| x |b\n|===\n", window.Editor.Buffer.Text),
        ], text: table);
    }

    [Theory]
    [InlineData("|===\n|¦\n|===\nf")]
    [InlineData("|===\n| ¦|b\n|===\n")]
    [InlineData("|===\n|a |¦\n|===\nf")]
    public void Deleting_in_an_empty_cell_leaves_the_source_alone(string marked)
    {
        foreach (Key key in new[] { Key.Backspace, Key.Delete, Key.Backspace.WithCtrl, Key.Delete.WithCtrl })
        {
            string source = marked.Replace("¦", "");
            Assert.Equal(source, Edit(marked, key));
            Assert.Equal(source, Edit(marked, Key.End, key));
        }
    }

    /// <summary>The source after the keys, with the caret.</summary>
    private static string Marked(string text, params Key[] keys)
    {
        string? result = null;
        Run((_, window, _) =>
        [
            () => window.NewKeyDownEvent(Key.E),
            () =>
            {
                window.View.PlaceCaret(text.IndexOf('¦'), null);
                foreach (Key key in keys) window.App!.Keyboard.RaiseKeyDownEvent(new Key(key));
                result = window.Editor.Buffer.Text.Insert(window.View.InsertionOffset, "¦");
            },
        ], text: text.Replace("¦", ""));
        return result!;
    }

    [Theory]
    [InlineData("|===\n| a¦ | b\n|===\n", "| a x")]
    [InlineData("|===\n| c | d\n\n| b | a¦\n|===\n", "| a x\n|===")]
    public void A_space_typed_at_the_end_of_a_cell_stays_in_it(string source, string expected) =>
        Assert.Contains(expected, Edit(source, Key.Space, Key.X));

    [Fact]
    public void A_space_typed_in_an_empty_cell_stays_in_it() =>
        Assert.Matches(@"^\|===\n\| +x +\| b\n\|===\n$", Edit("|===\n| ¦ | b\n|===\n", Key.Space, Key.X));
}
