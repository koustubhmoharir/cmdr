namespace Scratchpad.Core.Tests;

public class ReadTests
{
    private const string Header = ":termex-scratchpad: 1\n\n";

    private const string Design = "= Ideas\n:termex-scratchpad: 1\n:hardbreaks-option:\n\n"
        + ".Release plan\n[x=0,y=0,w=30]\n****\nShip *Friday*, see `notes.txt`.\nSecond line.\n****\n\n"
        + ".To do\n[x=-44,y=12,w=30]\n* first *bold*\n** nested\n\n"
        + ".Parts\n[%header,x=33,y=0,cols=\"12,5,7\"]\n|===\n|Name |Qty |Price\n\n|*Nut* |4 |3\n|===\n";

    private static void Reads(string text, params string[] blocks) =>
        Assert.Equal(string.Join('\n', blocks), string.Join('\n', PadAssert.Read(text).Blocks.Select(PadAssert.Describe)));

    [Fact]
    public void The_example_of_the_design()
    {
        Pad pad = PadAssert.Read(Design);
        Assert.Equal("= Ideas\n:termex-scratchpad: 1\n:hardbreaks-option:\n\n", pad.Header);
        Assert.Equal("\n", pad.Newline);
        Assert.Equal(
            [
                "TextBlock #1 'Release plan' 0,0 30x 'Ship *Friday*, see `notes.txt`.\\u000aSecond line.'",
                "ListBlock #2 'To do' -44,12 30x 0:'first *bold*' 1:'nested'",
                "GridBlock #3 'Parts' 33,0 x [12,5,7] True ('Name' 'Qty' 'Price') ('*Nut*' '4' '3')",
            ],
            pad.Blocks.Select(PadAssert.Describe));
        Assert.Equal(".To do\n[x=-44,y=12,w=30]\n* first *bold*\n** nested\n\n", pad.Blocks[1].Source);
    }

    [Theory]
    [InlineData(":termex-scratchpad: 1")]
    [InlineData(":termex-scratchpad: 1\n")]
    [InlineData("\n\n= T\n// a comment\n:Termex-Scratchpad: 1\n:long: a \\\nb\n\n\n")]
    [InlineData("\uFEFF:termex-scratchpad: 1\r\n")]
    public void A_header_alone(string text) => Assert.Empty(PadAssert.Read(text).Blocks);

    [Fact]
    public void The_newline_is_the_first_of_the_file_or_the_platforms()
    {
        Assert.Equal("\r\n", PadAssert.Read(":termex-scratchpad: 1\r\n:a:\n").Newline);
        Assert.Equal("\r", PadAssert.Read(":termex-scratchpad: 1\r").Newline);
        Assert.Equal(Environment.NewLine, PadAssert.Read(":termex-scratchpad: 1").Newline);
    }

    [Fact]
    public void Odd_but_legal_formatting_is_kept()
    {
        string text = ":termex-scratchpad: 1\r\n\r\n[h = \"5\" , role=\"a,b\", y='2',#id.big%opt, x=007 ]  \r\n.Late caption\r\n"
            + "******  \r\n  kept  \r\n\r\n****\r\n******\r\n[x=1,y=1,unknown]\r\n|====\r\n\r\n| a |  b\r\nmore\r\n| c |\r\n|====";
        Reads(
            text,
            "TextBlock #1 'Late caption' 7,2 x5 '  kept  \\u000a\\u000a****'",
            "GridBlock #2 null 1,1 x [~,~] False ('a' 'b\\u000amore') ('c' '')");
    }

    [Fact]
    public void Empty_lines_between_items_belong_to_the_list() => Reads(
        Header + "[x=0,y=0]\n* a\n  indented\n.git\n:a: b\n\n\n** b\n\n* c",
        "ListBlock #1 null 0,0 x 0:'a\\u000a  indented\\u000a.git\\u000a:a: b' 1:'b' 0:'c'");

    [Fact]
    public void Text_that_would_be_structure_loses_one_empty_reference()
    {
        Reads(
            Header + "[x=0,y=0]\n* {empty}\n{empty}\n{empty}** x\n{empty}{empty}* y\n{empty}plain\n{empty}  i\na {empty}\n{empty}* *\n",
            "ListBlock #1 null 0,0 x 0:'\\u000a\\u000a** x\\u000a{empty}* y\\u000a{empty}plain\\u000a  i\\u000aa \\u000a* *'");
        Reads(
            Header + "[x=0,y=0]\n* {empty}* *\n** {empty}* *\n* {empty}  b {empty}\n",
            "ListBlock #1 null 0,0 x 0:'* *' 1:'{empty}* *' 0:'  b '");
        Reads(
            Header + ".{empty}. c {empty}\n[x=0,y=0,cols=\"~,~\"]\n|===\n|{empty} |{empty}===\n|a\\|b\n{empty}// d |x\\\\|\n|===\n",
            "GridBlock #1 '. c ' 0,0 x [~,~] False ('' '===') ('a|b\\u000a// d' 'x\\u005c|')");
    }

    [Fact]
    public void A_header_row_by_the_implicit_rule_and_by_options()
    {
        Reads(Header + "[x=0,y=0]\n|===\n|a |b\n\n|c |d\n|===\n", "GridBlock #1 null 0,0 x [~,~] True ('a' 'b') ('c' 'd')");
        Reads(Header + "[x=0,y=0]\n|===\n\n|a |b\n\n|c |d\n|===\n", "GridBlock #1 null 0,0 x [~,~] False ('a' 'b') ('c' 'd')");
        Reads(Header + "[%noheader,x=0,y=0]\n|===\n|a\n\n|c\n|===\n", "GridBlock #1 null 0,0 x [~] False ('a') ('c')");
        Reads(Header + "[x=0,y=0,options=\"header\"]\n|===\n|a\n|===\n", "GridBlock #1 null 0,0 x [~] True ('a')");
    }

    [Fact]
    public void Without_cols_the_lines_up_to_the_second_that_starts_a_cell_give_the_columns() => Reads(
        Header + "[x=0,y=0]\n|===\n|a\nmore |b\n|c |d\n|===\n",
        "GridBlock #1 null 0,0 x [~,~] False ('a\\u000amore' 'b') ('c' 'd')");

    [Theory]
    [InlineData(":termex-scratchpad: 1\n", true)]
    [InlineData("\n= T\n:hardbreaks-option:\n:termex-scratchpad: 2\n", true)]
    [InlineData("Text\n:termex-scratchpad: 1\n", true)]
    [InlineData("= T\n\n:termex-scratchpad: 1\n", false)]
    [InlineData(":termex-scratchpad!:\n", false)]
    [InlineData("", false)]
    public void The_marker(string start, bool expected) => Assert.Equal(expected, PadReader.HasMarker(start));

    [Theory]
    [InlineData("", 1, "The header has no :termex-scratchpad: attribute")]
    [InlineData("= T\n", 1, "The header has no :termex-scratchpad: attribute")]
    [InlineData(":termex-scratchpad: 2\n", 1, "The scratchpad has version 2; this termex reads version 1")]
    [InlineData("= T\n:termex-scratchpad:\n", 2, "The scratchpad has no version")]
    [InlineData(":termex-scratchpad: 1\n:!termex-scratchpad:\n", 1, "The header has no :termex-scratchpad: attribute")]
    [InlineData(":termex-scratchpad: 1\nAuthor\n", 2, "This line is not part of the header")]
    [InlineData(":termex-scratchpad: 1\n= T\n", 2, "This line is not part of the header")]
    public void Header_errors(string text, int line, string message) => Fails(text, line, message);

    [Theory]
    [InlineData("Text", 1, "This line is not in a block")]
    [InlineData("// c", 1, "This line is not in a block")]
    [InlineData("+", 1, "This line is not in a block")]
    [InlineData("- a", 1, "This line is not in a block")]
    [InlineData("****\n****", 1, "The block has no position (x and y)")]
    [InlineData(".C\n* a", 2, "The block has no position (x and y)")]
    [InlineData("[x=1]\n****\n****", 1, "The block has no position (x and y)")]
    [InlineData("[x=0,y=0]", 1, "There is no block on the line below")]
    [InlineData("[x=0,y=0]\n\n****\n****", 1, "There is no block on the line below")]
    [InlineData("[x=0,y=0]\n[x=0,y=0]\n****\n****", 2, "The block has a second attribute line")]
    [InlineData(".a\n.b\n[x=0,y=0]\n****\n****", 2, "The block has a second caption")]
    [InlineData("[x=0,y=0]\nText", 2, "A block must be a sidebar, a bullet list or a table")]
    [InlineData("[x=0,y=0]\n----\n----", 2, "A block must be a sidebar, a bullet list or a table")]
    [InlineData("[x=0,y=0]\n,===\n,===", 2, "A block must be a sidebar, a bullet list or a table")]
    [InlineData("[x=0,y=0]\n* * *", 2, "This kind of list is not supported")]
    [InlineData("[x=0,y=0]\n. a", 2, "This kind of list is not supported")]
    [InlineData("[x=0,y=0]\n****\n*****", 2, "The block is not closed")]
    [InlineData("[x=0,y=0]\n|===\n|a", 2, "The block is not closed")]
    [InlineData("[x=0,y=0]\n** a", 2, "The first list item must have one *")]
    [InlineData("[x=0,y=0]\n* a\n*** b", 3, "This list item skips a level")]
    [InlineData("[x=0,y=0]\n* a\n+\nb", 3, "A list continuation (+) is not supported")]
    [InlineData("[x=0,y=0]\n* a\n// c", 3, "A comment is not supported in a block")]
    [InlineData("[x=0,y=0]\n* a\n- b", 3, "This kind of list is not supported")]
    [InlineData("[x=0,y=0]\n* a\n  . b", 3, "This kind of list is not supported")]
    [InlineData("[x=0,y=0]\n* a\n----", 3, "A block inside a list item is not supported")]
    [InlineData("[x=0,y=0]\n* a\nifdef::b[]", 3, "A conditional or include directive is not supported in a block")]
    [InlineData("[x=0,y=0]\n* a\n[x=0,y=0]\n****\n****", 3, "This line in a list item is not read as its text")]
    [InlineData("[x=0,y=0]\n* a\n+++", 3, "The first two lines of this list read as a section title")]
    [InlineData("[x=0,y=0]\n* a\n\nText", 4, "This line is not in a block")]
    [InlineData("[x=0,y=0]\n* a\n\n.Note:: b\n[x=0,y=0]\n****\n****", 4, "This line can be read as a list term; put the caption below the attributes")]
    [InlineData("[x=0,y=0]\n|===\n2+|a\n|===", 3, "Cell specifiers such as 2+| and a| are not supported")]
    [InlineData("[x=0,y=0]\n|===\na|a\n|===", 3, "Cell specifiers such as 2+| and a| are not supported")]
    [InlineData("[x=0,y=0]\n|===\n|Item a|b\n|===", 3, "Cell specifiers such as 2+| and a| are not supported")]
    [InlineData("[x=0,y=0]\n|===\n|a 3*|b\n|===", 3, "Cell specifiers such as 2+| and a| are not supported")]
    [InlineData("[x=0,y=0]\n|===\nabc\n|===", 3, "Text before the first cell of a table is not supported")]
    [InlineData("[x=0,y=0]\n|===\n|a\n\nb\n|===", 4, "A cell has an empty line")]
    [InlineData("[x=0,y=0]\n|===\n|a\n// b\n|===", 4, "A comment is not supported in a block")]
    [InlineData("[x=0,y=0]\n|===\n|===", 2, "The table has no cells")]
    [InlineData("[x=0,y=0,cols=\"~,~\"]\n|===\n|a |b\n|c\n|===", 5, "The last row of the table is not full")]
    [InlineData("[x=0,y=0,cols=\"1,2*3\"]\n|===\n|===", 1, "cols takes only column widths as positive numbers and ~")]
    [InlineData("[x=0,y=0,cols=\"1;2\"]\n|===\n|===", 1, "cols takes only column widths as positive numbers and ~")]
    [InlineData("[x=0,y=0,cols=\"0,1\"]\n|===\n|===", 1, "cols takes only column widths as positive numbers and ~")]
    [InlineData("[x=0,y=0,cols=\"1*0\"]\n|===\n|===", 1, "cols takes only column widths as positive numbers and ~")]
    [InlineData("[x=0,y=0,cols=\"1*2,3\"]\n|===\n|===", 1, "cols takes only column widths as positive numbers and ~")]
    [InlineData("[x=0,y=0,cols=3]\n|===\n|===", 1, "cols with a single number is a number of columns, which is not supported")]
    [InlineData("[x=0,y=0,format=csv]\n|===\n|===", 1, "The table attribute format is not supported")]
    [InlineData("[x=0,y=0,separator=;]\n|===\n|===", 1, "The table attribute separator is not supported")]
    [InlineData("[x=0,y=0,x=1]\n****\n****", 1, "The block has x twice")]
    [InlineData("[x=\"0\"1,y=0]\n****\n****", 1, "There is text after the value of x")]
    [InlineData("[x=1000001,y=0]\n****\n****", 1, "x must be a whole number from -1000000 to 1000000")]
    [InlineData("[x=0,y=+1]\n****\n****", 1, "y must be a whole number from -1000000 to 1000000")]
    [InlineData("[x=0,y=0,w=2]\n****\n****", 1, "w must be a whole number from 3 to 10000")]
    [InlineData("[x=0,y=0,h=10001]\n****\n****", 1, "h must be a whole number from 3 to 10000")]
    public void Block_errors(string body, int line, string message) => Fails(Header + body, line + 2, message);

    [Fact]
    public void A_file_over_the_limit() =>
        Fails(Header + new string('\u00e9', PadLimits.MaxBytes / 2), 1, "The scratchpad is larger than 1 MB");

    private static void Fails(string text, int line, string message)
    {
        PadReadResult result = PadReader.Read(text);
        Assert.False(result.Success);
        Assert.Equal(new PadFormatError(line, message), result.Error);
    }
}
