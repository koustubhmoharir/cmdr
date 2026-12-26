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
}
