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
}
