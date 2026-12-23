using System.Collections.Immutable;

namespace Scratchpad.Core.Tests;

public class EditTests
{
    private const string Header = ":termex-scratchpad: 1\n\n";

    private static Pad Read(string body) => PadAssert.Read(Header + body);

    private static void Is(Pad pad, string body)
    {
        Assert.Equal(Header + body, pad.Text);

        // The model is what a reader of the text gets, but for the ids.
        PadAssert.Equal(PadAssert.Read(pad.Text).Blocks, pad.Blocks.Select((block, index) => block with { Id = index + 1 }));
    }

    [Fact]
    public void A_new_scratchpad()
    {
        Assert.Equal(":termex-scratchpad: 1\r\n:hardbreaks-option:\r\n", Pad.Empty("\r\n").Text);
        Assert.Throws<ArgumentException>(() => Pad.Empty("\n\n"));
    }

    [Fact]
    public void Adding_blocks()
    {
        Pad pad = Pad.Empty("\n")
            .Add(new TextBlock { Content = "Ship.\n*****  ", Caption = "Plan", Width = 30 })
            .Add(new ListBlock { Items = [new(0, "a\n\nb"), new(1, "- c")], X = -4, Y = 2, Height = 5 })
            .Add(new GridBlock
            {
                ColumnWidths = [12, null],
                Rows = [["Name", "a|b"], ["", "x\n* y "], ["===", ""]],
                HasHeader = true,
            });

        Assert.Equal(
            ":termex-scratchpad: 1\n:hardbreaks-option:\n\n"
            + ".Plan\n[x=0,y=0,w=30]\n******\nShip.\n*****  \n******\n\n"
            + "[x=-4,y=2,h=5]\n* a\n{empty}\nb\n** - c\n\n"
            + "[%header,x=0,y=0,cols=\"12,~\"]\n|===\n|Name |a\\|b\n\n| |x\n{empty}* y {empty}\n|{empty}=== |\n|===\n",
            pad.Text);
        Assert.Equal([1, 2, 3], pad.Blocks.Select(block => block.Id));
        PadAssert.Equal(PadAssert.Read(pad.Text).Blocks, pad.Blocks);
    }

    [Theory]
    [InlineData(":termex-scratchpad: 1", "\n\n")]
    [InlineData(":termex-scratchpad: 1\n", "\n")]
    [InlineData(":termex-scratchpad: 1\n\n\n", "")]
    public void Adding_after_a_header(string header, string added)
    {
        Pad pad = PadAssert.Read(header).Add(new TextBlock());
        Assert.Equal(header + added.Replace("\n", pad.Newline) + string.Join(pad.Newline, "[x=0,y=0]", "****", "****", ""), pad.Text);
    }

    [Fact]
    public void Adding_after_a_block_without_a_final_line_break()
    {
        Pad pad = Read("[x=0,y=0]\n* a").Add(new ListBlock { Items = [new(0, "b")] });
        Is(pad, "[x=0,y=0]\n* a\n\n[x=0,y=0]\n* b\n");
        Assert.Equal(2, pad.Blocks[1].Id);
        Assert.Equal(3, pad.Remove(2).Add(new TextBlock()).Blocks[1].Id);
    }

    [Fact]
    public void Removing()
    {
        Pad pad = Read("[x=0,y=0]\n* a\n\n[x=1,y=0]\n****\n****\n[x=2,y=0]\n* c");
        Is(pad.Remove(2), "[x=0,y=0]\n* a\n\n[x=2,y=0]\n* c");
        Is(pad.Remove(3), "[x=0,y=0]\n* a\n\n[x=1,y=0]\n****\n****\n");
        Is(pad.Remove(1).Remove(2).Remove(3), "");
        Assert.Throws<ArgumentException>(() => pad.Remove(4));
    }

    private const string Odd = "[h = \"5\" , role=\"a,b\", y='2',#id.big%opt, x=007 ]  \r\n.Caption \r\n"
        + "******  \r\n  kept  \r\n******\r\n\r\n\r\n[x=1,y=1]\r\n****\r\n****\r\n";

    [Fact]
    public void A_change_of_place_and_size_writes_those_values_only()
    {
        Pad pad = Read(Odd);
        Pad changed = pad.With(pad.Blocks[0] with { X = -1, Y = 20, Height = 1000, Width = 9 });
        Is(changed, "[h = \"1000\" , role=\"a,b\", y='20',#id.big%opt, x=-1,w=9 ]  \r\n.Caption \r\n"
            + "******  \r\n  kept  \r\n******\r\n\r\n\r\n[x=1,y=1]\r\n****\r\n****\r\n");
        Assert.Same(pad.Blocks[1], changed.Blocks[1]);
        Assert.Same(pad, pad.With(pad.Blocks[0]));
    }

    [Theory]
    [InlineData("[x=1,y=1,w=5,h=4]", "[x=1,y=1,h=4]")]
    [InlineData("[w=5,x=1,y=1]", "[x=1,y=1]")]
    [InlineData("[x=1,w=\"5\" ,y=1]", "[x=1,y=1]")]
    [InlineData("[x=1,y=1, w=5]", "[x=1,y=1]")]
    public void A_removed_width_takes_its_comma(string before, string after)
    {
        Pad pad = Read(before + "\n****\n****\n");
        Is(pad.With(pad.Blocks[0] with { Width = null }), after + "\n****\n****\n");
    }

    [Fact]
    public void A_new_width_and_height_follow_the_values_before_them()
    {
        Pad pad = Read("[x=1,y=1,role=r]\n****\n****\n");
        Is(pad.With(pad.Blocks[0] with { Width = 3, Height = 4 }), "[x=1,y=1,w=3,h=4,role=r]\n****\n****\n");
    }

    [Fact]
    public void A_change_of_content_keeps_the_caption_and_the_attribute_line()
    {
        Pad pad = Read(Odd);
        var block = (TextBlock)pad.Blocks[0];
        string head = "[h = \"5\" , role=\"a,b\", y='2',#id.big%opt, x=007 ]  \r\n.Caption \r\n";
        string rest = "\r\n\r\n\r\n[x=1,y=1]\r\n****\r\n****\r\n";
        Is(pad.With(block with { Content = "a\rb" }), head + "******  \na\nb\n******" + rest);
        Is(pad.With(block with { Content = "******" }), head + "*******\n******\n*******" + rest);
    }

    [Fact]
    public void A_change_of_caption()
    {
        Pad pad = Read("[x=0,y=0]\n****\n a\n****");
        Is(pad.With(pad.Blocks[0] with { Caption = " b" }), ".{empty} b\n[x=0,y=0]\n****\n a\n****");
        Assert.Throws<ArgumentException>(() => pad.With(pad.Blocks[0] with { Caption = "a\nb" }));
        pad = Read(".c\n[x=0,y=0]\n****\n****\n");
        Is(pad.With(pad.Blocks[0] with { Caption = "" }), "[x=0,y=0]\n****\n****\n");
        Is(pad.With(pad.Blocks[0] with { Caption = "..." }), ".{empty}...\n[x=0,y=0]\n****\n****\n");
    }

    [Fact]
    public void A_rewritten_list_has_no_empty_lines_between_items()
    {
        Pad pad = Read("[x=0,y=0]\n* a\n\n** b\n\n[x=0,y=0]\n****\n****\n");
        Is(pad.With((ListBlock)pad.Blocks[0] with { Items = [new(0, "a"), new(1, "c")] }),
            "[x=0,y=0]\n* a\n** c\n\n[x=0,y=0]\n****\n****\n");
    }

    [Fact]
    public void Column_widths_change_in_the_attribute_line_only()
    {
        Pad pad = Read("[x=0,y=0,cols=\"1, 2\"]\n|===\n| a |  b\n|===\n");
        var grid = (GridBlock)pad.Blocks[0];
        Is(pad.With(grid with { ColumnWidths = [3, null] }), "[x=0,y=0,cols=\"3,~\"]\n|===\n| a |  b\n|===\n");
        Assert.Same(pad, pad.With(grid with { ColumnWidths = [1, 2] }));

        pad = Read("[x=0,y=0]\n|===\n| a |  b\n|===\n");
        Is(pad.With((GridBlock)pad.Blocks[0] with { ColumnWidths = [3, 4] }), "[x=0,y=0,cols=\"3,4\"]\n|===\n| a |  b\n|===\n");

        pad = Read("[x=0,y=0,cols=~]\n|===\n|a\n|===\n");
        Is(pad.With((GridBlock)pad.Blocks[0] with { ColumnWidths = [12] }), "[x=0,y=0,cols=\"1*12\"]\n|===\n|a\n|===\n");
        Is(pad.With((GridBlock)pad.Blocks[0] with { ColumnWidths = [null, 2], Rows = [["a", "b"]] }),
            "[x=0,y=0,cols=\"~,2\"]\n|===\n|a |b\n|===\n");
    }

    [Theory]
    [InlineData("[x=0,y=0]", "[x=0,y=0,cols=\"~,~\"]", "[%header,x=0,y=0,cols=\"~,~\"]")]
    [InlineData("[#a,x=0,y=0]", "[#a,x=0,y=0,cols=\"~,~\"]", "[#a%header,x=0,y=0,cols=\"~,~\"]")]
    [InlineData("[a b,x=0,y=0]", "[a b,x=0,y=0,cols=\"~,~\"]", "[a b,x=0,y=0,cols=\"~,~\",options=header]")]
    public void A_rewritten_grid_says_that_it_has_a_header(string before, string plain, string header)
    {
        Pad pad = Read(before + "\n|===\n|a |b\n\n|c |d\n|===\n");
        var grid = (GridBlock)pad.Blocks[0];
        Assert.True(grid.HasHeader);

        // The implicit header is made explicit when the content is written.
        Pad changed = pad.With(grid with { Rows = [["a\ne", "b"], ["c", "d"]] });
        Is(changed, header + "\n|===\n|a\ne |b\n\n|c |d\n|===\n");

        Is(changed.With((GridBlock)changed.Blocks[0] with { HasHeader = false }), plain + "\n|===\n|a\ne |b\n|c |d\n|===\n");
    }

    [Theory]
    [InlineData("[%header,x=0,y=0]", "[x=0,y=0,cols=\"~\"]")]
    [InlineData("[x=0,%header,y=0,options=\"header,footer\"]", "[x=0,%header,y=0,options=\"footer\",cols=\"~\"]")]
    [InlineData("[x=0,y=0,opts=header]", "[x=0,y=0,cols=\"~\"]")]
    public void A_header_is_taken_out_of_the_attribute_line(string before, string after)
    {
        Pad pad = Read(before + "\n|===\n|a\n|===\n");
        Is(pad.With((GridBlock)pad.Blocks[0] with { HasHeader = false }), after + "\n|===\n|a\n|===\n");
    }

    [Fact]
    public void A_term_delimiter_gets_an_empty_reference()
    {
        Pad pad = Pad.Empty("\n")
            .Add(new ListBlock { Items = [new(0, "a:: b;;\nstd:: x\nstd::x\n::::"), new(1, "c;;")], Caption = "Note:: d" });

        Assert.Equal(
            ":termex-scratchpad: 1\n:hardbreaks-option:\n\n.Note::{empty} d\n[x=0,y=0]\n"
            + "* a:: b;;{empty}\nstd::{empty} x\nstd::x\n::::{empty}\n** c;;{empty}\n",
            pad.Text);
        PadAssert.Equal(pad.Blocks, PadAssert.Read(pad.Text).Blocks);
    }

    [Fact]
    public void A_line_that_could_underline_a_title_gets_an_empty_reference()
    {
        Pad pad = Pad.Empty("\n").Add(new ListBlock { Items = [new(0, "ab\n----\n+++")] });

        Assert.EndsWith("* ab\n{empty}----\n{empty}+++\n", pad.Text);
        PadAssert.Equal(pad.Blocks, PadAssert.Read(pad.Text).Blocks);
    }

    [Fact]
    public void A_caption_keeps_its_place()
    {
        Pad pad = Read("[x=0,y=0]\n.c\n****\n****\n");
        Is(pad.With(pad.Blocks[0] with { Caption = "d::" }), "[x=0,y=0]\n.d::{empty}\n****\n****\n");
    }

    [Fact]
    public void Values_that_cannot_be_written()
    {
        Pad pad = Pad.Empty("\n");
        PadBlock[] invalid =
        [
            new TextBlock { X = 1_000_001 },
            new TextBlock { Y = int.MinValue },
            new TextBlock { Width = 2 },
            new TextBlock { Height = 10_001 },
            new TextBlock { Caption = "a\rb" },
            new TextBlock { Content = null! },
            new ListBlock(),
            new ListBlock { Items = [new(1, "a")] },
            new ListBlock { Items = [new(0, "a"), new(2, "b")] },
            new ListBlock { Items = [new(0, "a"), new(-1, "b")] },
            new GridBlock(),
            new GridBlock { ColumnWidths = [0, null] },
            new GridBlock { ColumnWidths = [.. new int?[1001]] },
            new GridBlock { ColumnWidths = [null, null], Rows = [["a"]] },
            new GridBlock { ColumnWidths = [null], Rows = default },
            new GridBlock { ColumnWidths = [null], Rows = [default(ImmutableArray<string>)] },
        ];
        Assert.All(invalid, block => Assert.Throws<ArgumentException>(() => pad.Add(block)));

        Pad one = pad.Add(new TextBlock());
        Assert.Throws<ArgumentException>(() => one.With(new ListBlock { Id = 1, Items = [new(0, "a")] }));
        Assert.Throws<ArgumentException>(() => one.With(new TextBlock { Id = 2 }));
    }
}
