using Mdedit.Core.Editing;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

/// <summary>Bold, italic and coloured text. <c>¦</c> is the caret and <c>«</c> the other end of a selection.</summary>
public class FormatTests
{
    private static PadEditor Inside(PadBlock block, string marked, int item = 0)
    {
        int caret = marked.Replace("«", string.Empty).IndexOf('¦');
        int anchor = marked.Replace("¦", string.Empty).IndexOf('«');
        PadEditor editor = Open(block).Into();
        if (block is not TextBlock)
        {
            for (int step = 0; step < item; step++)
            {
                editor.Move(PadDirection.Down);
            }

            editor.Enter();
        }

        editor.ToggleSource();
        editor.ToStart();
        for (int step = 0; step < (anchor < 0 ? caret : anchor); step++)
        {
            editor.Move(PadDirection.Right);
        }

        for (int step = anchor < 0 ? caret : anchor; step != caret; step += Math.Sign(caret - step))
        {
            editor.Move(caret > step ? PadDirection.Right : PadDirection.Left, extend: true);
        }

        return editor;
    }

    private static string Plain(string marked) => marked.Replace("«", string.Empty).Replace("¦", string.Empty);

    private static string Marked(PadEditor editor)
    {
        var cursor = (TextCursor)editor.Cursor;
        PadBlock block = editor.Pad.Blocks[0];
        string text = block switch
        {
            TextBlock whole => whole.Content,
            ListBlock list => list.Items[cursor.Place.Row].Text,
            _ => ((GridBlock)block).Rows[cursor.Place.Row][cursor.Place.Column],
        };
        text = text.Insert(cursor.Offset, "¦");
        return cursor.Offset == cursor.Anchor ? text : text.Insert(cursor.Anchor + (cursor.Anchor > cursor.Offset ? 1 : 0), "«");
    }

    private static string Items(PadEditor editor) => string.Join('/', ((ListBlock)editor.Pad.Blocks[0]).Items.Select(item => item.Text));

    private static string Cells(PadEditor editor) => string.Join(';', ((GridBlock)editor.Pad.Blocks[0]).Rows.Select(row => string.Join(',', row)));

    [Theory]
    [InlineData("one «two¦ three", "one *«two¦* three")]
    [InlineData("one ¦two« three", "one *¦two«* three")]
    [InlineData("one *«two¦* three", "one «two¦ three")]
    [InlineData("one tw¦o", "one *tw¦o*")]
    [InlineData("one *two¦*", "one *two*¦")]
    [InlineData("one ¦", "one *¦*")]
    [InlineData("one *¦*", "one ¦")]
    [InlineData("a|b «c¦", "a|b *«c¦*")]
    [InlineData("in«si¦de", "in**«si¦**de")]
    public void Bold_inside_every_kind_of_text(string before, string after)
    {
        foreach (PadBlock block in new PadBlock[]
        {
            Text(Plain(before), w: 30, h: 5), List(0, 0, (0, Plain(before))), Grid(0, 0, [20], false, [Plain(before)]),
        })
        {
            PadEditor editor = Inside(block, before);
            Assert.Equal(before, Marked(editor));
            Assert.Null(editor.ToggleBold());
            Assert.Equal(after, Marked(editor));
        }
    }

    [Fact]
    public void An_empty_text_gets_marks_to_type_in()
    {
        PadEditor editor = Inside(Grid(0, 0, [9], false, [""]), "¦");
        Assert.Null(editor.ToggleBold());
        editor.Type("a");
        Assert.Null(editor.ToggleBold());
        editor.Type(" b");
        Assert.Equal("*a* b¦", Marked(editor));
    }

    [Fact]
    public void Formats_combine_and_a_step_is_undone_at_once()
    {
        PadEditor editor = Inside(Text("one two three"), "one «two¦ three");
        Assert.Null(editor.ToggleItalic());
        Assert.Null(editor.ToggleBold());
        Assert.Null(editor.SetColor("red"));
        Assert.Equal("[x=0,y=0]\n****\none [.red]#*_two_*# three\n****", Source(editor));
        Assert.Null(editor.SetColor("blue"));
        Assert.Equal("[x=0,y=0]\n****\none [.blue]#*_two_*# three\n****", Source(editor));
        editor.Undo();
        Assert.Equal("[x=0,y=0]\n****\none [.red]#*_two_*# three\n****", Source(editor));
        Assert.Null(editor.SetColor(null));
        Assert.Equal("[x=0,y=0]\n****\none *_two_* three\n****", Source(editor));
    }

    [Theory]
    [InlineData("one t¦wo", "one [.teal]#t¦wo#")]
    [InlineData("on«e tw¦o", "on[.teal]##«e tw¦##o")]
    [InlineData("[.red]#one ¦two«#", "[.red]#one# [.teal]#¦two«#")]
    [InlineData("a\n«b\nc¦ d", "a\n[.teal]#«b\nc¦# d")]
    public void A_color_inside_a_text(string before, string after)
    {
        PadEditor editor = Inside(Text(Plain(before)), before);
        Assert.Equal(before, Marked(editor));
        Assert.Null(editor.SetColor("teal"));
        Assert.Equal(after, Marked(editor));
    }

    [Fact]
    public void Selected_items_are_formatted_as_a_whole()
    {
        PadEditor editor = Open(List(0, 0, (0, "one"), (1, "*two*"), (0, "+ x\nmore"), (0, "last"))).Into();
        editor.Move(PadDirection.Down, extend: true);
        editor.Move(PadDirection.Down, extend: true);
        PadCursor cursor = editor.Cursor;

        Assert.Null(editor.ToggleBold());
        Assert.Equal("*one*/*two*/*+ x\nmore*/last", Items(editor));
        Assert.Null(editor.SetColor("green"));
        Assert.Equal("[.green]#*one*#/[.green]#*two*#/[.green]#*+ x\nmore*#/last", Items(editor));
        Assert.Null(editor.ToggleBold());
        Assert.Null(editor.SetColor(null));
        Assert.Equal("one/two/+ x\nmore/last", Items(editor));
        Assert.Equal(cursor, editor.Cursor);
    }

    [Fact]
    public void Selected_cells_are_formatted_as_a_whole_and_empty_ones_stay_empty()
    {
        PadEditor editor = Open(Grid(0, 0, [5, 5], false, ["a", ""], ["b c", "* d"], ["e", "f"])).Into();
        editor.Move(PadDirection.Right, extend: true);
        editor.Move(PadDirection.Down, extend: true);

        Assert.Null(editor.SetColor("yellow"));
        Assert.Equal("[.yellow]#a#,;[.yellow]#b c#,[.yellow]#* d#;e,f", Cells(editor));
        Assert.Null(editor.ToggleItalic());
        Assert.Null(editor.SetColor(null));
        Assert.Equal("_a_,;_b c_,_* d_;e,f", Cells(editor));
        editor.Undo();
        editor.Undo();
        editor.Undo();
        Assert.Equal("a,;b c,* d;e,f", Cells(editor));
    }

    [Fact]
    public void Where_there_is_no_text_a_message_says_so()
    {
        PadEditor editor = Open(Grid(0, 0, [5], false, [""]));
        Assert.Equal(InlineFormatter.NothingToFormat, editor.ToggleBold());
        editor.Into();
        Assert.Equal(InlineFormatter.NothingToFormat, editor.SetColor("red"));
        Assert.Equal(InlineFormatter.InBlock, Inside(Text("----\nab\n----", w: 20, h: 6), "----\n«ab¦\n----").ToggleBold());
        Assert.False(editor.CanUndo);
    }

    [Fact]
    public void Colored_text_is_drawn_with_the_name_of_its_color()
    {
        PadEditor editor = Open(
            Text("a [.red]#b *c* [.blue]##d### [.other]#e#"), List(0, 5, (0, "[.gray]#x y#")), Grid(0, 10, [4], false, ["z [.teal]_q_"]));
        string Colors(int block, int row) => string.Join(' ', editor.Layout.Block(editor.Pad.Blocks[block].Id)!.Row(row)
            .Where(cell => cell.Color is not null).Select(cell => $"{cell.Text}:{cell.Color}"));

        Assert.Equal("b:red  :red c:red  :red d:blue", Colors(0, 1));
        Assert.Equal("x:gray  :gray y:gray", Colors(1, 1));
        Assert.Equal("q:teal", Colors(2, 1));
    }

    [Fact]
    public void The_file_keeps_the_format_when_it_is_read_again()
    {
        PadEditor editor = Open(Grid(0, 0, [9, 9], false, ["a|b", "x"], ["", "y"])).Into();
        editor.SelectAll();
        Assert.Null(editor.ToggleBold());
        Assert.Null(editor.SetColor("purple"));
        var read = Assert.IsType<GridBlock>(Assert.Single(PadReader.Read(editor.Pad.Text).Pad!.Blocks));
        Assert.Equal("[.purple]#*a|b*#", read.Rows[0][0]);
        Assert.Equal("[.purple]#*y*#", read.Rows[1][1]);
    }
}
