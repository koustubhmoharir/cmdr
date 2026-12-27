using Mdedit.Core.Editing;

namespace Mdedit.Core.Tests;

public sealed class AsciidocTableEditTests
{
    [Theory]
    [InlineData("|===\n|one|two\n|===\n", "one", "two")]
    [InlineData("[cols=2,options=header]\n|===\n|one|two\n|===\n", "one", "two")]
    public void Parser_exposes_compact_cell_ranges(string text, string first, string second)
    {
        var model = AsciidocSyntax.Instance.Parse(text).Blocks[0].Table!;
        var a = model.SourceCells[0][0]!;
        var b = model.SourceCells[0][1]!;
        Assert.Equal(first, text[a.Start..a.End]);
        Assert.Equal(second, text[b.Start..b.End]);
    }

    [Fact]
    public void Repeated_cell_maps_only_its_original()
    {
        const string text = "|===\n2*|word\n|===\n";
        var table = AsciidocSyntax.Instance.Parse(text).Blocks[0].Table!;
        var cells = table.SourceCells.SelectMany(row => row).ToArray();
        var original = Assert.Single(cells, cell => cell != null)!;
        Assert.Equal("word", text[original.Start..original.End]);
    }

    [Fact]
    public void Ordinary_rows_have_cell_ranges()
    {
        const string text = "|===\n| one | two\n| three | four\n|===\n";
        var document = AsciidocSyntax.Instance.Parse(text);
        var table = AsciidocTables.Parse(text, document.Blocks[0]);
        Assert.NotNull(table);
        Assert.Equal("two", text[table.Rows[0][1].Start..table.Rows[0][1].End]);
    }

    [Theory]
    [InlineData("|===\n| a\\|b | *bold*\n|===\n", "a\\|b", "*bold*")]
    [InlineData("|===\n| | second\n|===\n", "", "second")]
    public void Escaped_delimiters_empty_and_formatted_cells_keep_their_source(string text, string first, string second)
    {
        var document = AsciidocSyntax.Instance.Parse(text);
        var table = AsciidocTables.Parse(text, document.Blocks[0]);
        Assert.NotNull(table);
        Assert.Equal(first, text[table.Rows[0][0].Start..table.Rows[0][0].End]);
        Assert.Equal(second, text[table.Rows[0][1].Start..table.Rows[0][1].End]);
    }

    [Theory]
    [InlineData("|===\n2*|one\n|===\n")]
    [InlineData("|===\na|one\n\n* two\n|===\n")]
    public void Complex_cells_are_not_parsed_as_simple(string text)
    {
        var document = AsciidocSyntax.Instance.Parse(text);
        Assert.Null(AsciidocTables.Parse(text, document.Blocks[0]));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("a", "a")]
    [InlineData("a\n", "a")]
    [InlineData("a\r\n", "a")]
    [InlineData("a\r", "a")]
    [InlineData("a\nb", null)]
    [InlineData("a\n\n", null)]
    [InlineData("\na", null)]
    public void A_cell_takes_one_line(string text, string? line) => Assert.Equal(line, AsciidocTables.OneLine(text));

    [Theory]
    [InlineData("|a|b", 1, 2, 2, "|ax|b", "|ax |b")]
    [InlineData("| |b", 2, 2, 2, "| x|b", "| x |b")]
    [InlineData("|a |b", 1, 2, 2, "|ax |b", "|ax |b")]
    [InlineData("|ac|b", 1, 3, 2, "|axc|b", "|axc|b")]
    [InlineData("| q*b*|c", 2, 6, 5, "| q|c", "| q |c")]
    [InlineData("|a|b", 1, 2, 2, "||b", "||b")]
    [InlineData("|a|b", 1, 2, 2, "|a|b", "|a|b")]
    public void Edited_cell_text_stays_apart_from_the_next_delimiter(string old, int start, int cellEnd, int end, string edited, string expected)
    {
        var plan = AsciidocTables.Separate(new(edited, 0), old, new(start, cellEnd), end);
        Assert.Equal(expected, plan.Text);
    }
}
