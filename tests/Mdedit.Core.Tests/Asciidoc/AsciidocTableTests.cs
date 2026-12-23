using Mdedit.Core.Render;
using Mdedit.Core.Tests.Render;
using static Mdedit.Core.Tests.Asciidoc.AdocDump;

namespace Mdedit.Core.Tests.Asciidoc;

/// <summary>Tables: the formats, the columns, the header and the cell specifiers.</summary>
public sealed class AsciidocTableTests
{
    [Theory]
    [InlineData("|===\n|a |b\n|c |d\n|===", "Table a | b // c | d")]
    [InlineData("|===\n|a |b\n\n|c |d\n|===", "Table head: {strong:a} | {strong:b} // c | d")]
    [InlineData("[%header]\n|===\n|a\n|b\n|===", "Table head: {strong:a} // b")]
    [InlineData("[options=\"header\"]\n|===\n|a|b\n|===", "Table head: {strong:a} | {strong:b}")]
    [InlineData("[cols=\"1,1\"]\n|===\n|a\n|b\n|c\n|d\n|===", "Table a | b // c | d")]
    [InlineData("[cols=3*]\n|===\n|a|b|c|d|e|f\n|===", "Table a | b | c // d | e | f")]
    [InlineData("|===\n|a|b\n3*|x\n|y\n|===", "Table a | b // x | x // x | y")]
    [InlineData("|===\n|a|b\n2+|w\n|===", "Table a | b // w | ")]
    [InlineData("|===\n|a|b\n.2+|t|r1\n|r2\n|===", "Table a | b // t | r1 //  | r2")]
    [InlineData("|===\n|a \\| b\n|===", "Table a | b")]
    [InlineData("|===\n|one\ntwo\n\nthree\n|===", "Table one two three")]
    [InlineData("[cols=\"e,m\"]\n|===\n|a|b\n|===", "Table {em:a} | {code:b}")]
    [InlineData("|===\ns|a h|b a|*c*\n|===", "Table {strong:a} | {strong:b} | {strong:c}")]
    [InlineData("|===\n|a\n|===\n", "Table a")]
    [InlineData(",===\na,\"b, c\",\"d \"\"e\"\"\"\n,===", "Table a | b, c | d \"e\"")]
    [InlineData(":===\na:b\n:===", "Table a | b")]
    [InlineData("[format=csv]\n|===\na,b\n|===", "Table a | b")]
    [InlineData("|===\n!===\n!a\n!===\n|===", "Table !=== !a !===")]
    [InlineData("|===\n// c\n|a\n|===", "Table a")]
    public void Cells(string source, string expected) => Assert.Equal(expected, Of(source));

    [Fact]
    public void Columns_are_aligned_by_their_specifiers()
    {
        TableModel table = Parse("[cols=\"<1,^2,>.^3e\"]\n|===\n|a|b|c\n|===").Blocks[0].Table!;

        Assert.Equal(new[] { ColumnAlignment.Left, ColumnAlignment.Center, ColumnAlignment.Right }, table.Alignments);
    }

    [Fact]
    public void Rows_and_cells_have_their_places_in_the_source()
    {
        const string Source = "|===\n|a |\n|===";
        RenderBlock block = Parse(Source).Blocks[0];
        TableRowModel row = Assert.Single(block.Table!.Rows);

        Assert.Equal(5, block.Start + row.Start);
        Assert.Equal("a@6", RenderDump.Cells(block, 0));
        Assert.Equal(new[] { 8, 9 }, row.Positions.Select(position => block.Start + position));
        Assert.Equal(7, block.Start + row.ContentEnds[0]);
        Assert.Equal(Cell.Synthetic, row.ContentEnds[1]);
    }

    [Fact]
    public void A_table_never_has_more_than_a_thousand_columns()
    {
        RenderBlock block = Parse("[cols=\"5000*\"]\n|===\n" + string.Concat(Enumerable.Repeat("|a", 1000)) + "\n|===").Blocks[0];

        Assert.Equal(1000, block.Table!.Alignments.Length);
    }

    [Fact]
    public void A_table_without_a_full_row_is_shown_as_written()
    {
        Assert.Equal("Raw: {Html:|===} / {Html:|===}", Of("|===\n|==="));
        Assert.Equal("Raw: {Html:[cols=2*]} / {Html:|===} / {Html:|a} / {Html:|===}", Of("[cols=2*]\n|===\n|a\n|==="));
    }
}
