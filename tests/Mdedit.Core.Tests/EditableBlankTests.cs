using Mdedit.Core.Render;

namespace Mdedit.Core.Tests;

public sealed class EditableBlankTests
{
    private static DocumentLayout Layout(string source, bool editable = true, bool asciidoc = false) =>
        DocumentLayout.Build(RenderDocument.Parse(source), 80, new LayoutCache(), editable: editable, asciidoc: asciidoc);

    [Theory]
    [InlineData("a\n\n\n\nb", 2, 3, 4)]
    [InlineData("a\r\n\r\n\r\n\r\nb", 2, 5, 4)]
    [InlineData("a\n\n\nb", 2, 3, 3)]
    public void Interior_rows_map_to_physical_line_starts(string source, int line, int offset, int nextLine)
    {
        var layout = Layout(source);
        Assert.Equal(offset, layout.BlankOffset(line));
        Assert.Equal(offset, layout.OffsetAt(line, 0));
        Assert.Equal((line, 2), layout.PositionOf(offset));
        Assert.Equal("  b", layout.TextOf(nextLine));
    }

    [Theory]
    [InlineData("\n", false)]
    [InlineData("\r\n", false)]
    [InlineData("\n", true)]
    [InlineData("\r\n", true)]
    public void Filling_any_empty_paragraph_preserves_its_row_and_the_following_heading(string newline, bool asciidoc)
    {
        const int width = 18;
        string first = asciidoc ? "*A much longer comment that wraps:*" : "**A much longer comment that wraps:**";
        string heading = asciidoc ? "== Next" : "## Next";
        DocumentLayout Build(string text) => DocumentLayout.Build(
            asciidoc ? AsciidocSyntax.Instance.Parse(text) : RenderDocument.Parse(text),
            width, new LayoutCache(), editable: true, asciidoc: asciidoc);

        for (int breaks = 4; breaks <= 10; breaks++)
        {
            string source = first + string.Concat(Enumerable.Repeat(newline, breaks)) + heading;
            var before = Build(source);
            Assert.Equal(breaks - 3, Enumerable.Range(0, before.LineCount).Count(i => before.BlankOffset(i) != null));
            for (int line = 0; line < before.LineCount; line++)
            {
                if (before.BlankOffset(line) is not { } offset) continue;
                var after = Build(source.Insert(offset, "x"));
                Assert.Equal(before.PositionOf(offset), after.PositionOf(offset));
                Assert.Equal(before.LineCount, after.LineCount);
                Assert.Equal(before.PositionOf(source.Length - 1), after.PositionOf(source.Length));
            }
        }
    }

    [Fact]
    public void Leading_and_trailing_rows_map_including_end_of_file()
    {
        var leading = Layout("\n\na");
        Assert.Equal(0, leading.BlankOffset(0));
        Assert.Equal((0, 2), leading.PositionOf(0));
        var trailing = Layout("a\n\n\n");
        Assert.Equal(3, trailing.BlankOffset(2));
        Assert.Equal(4, trailing.BlankOffset(3));
        Assert.Equal((3, 2), trailing.PositionOf(4));
    }

    [Fact]
    public void Ordinary_layout_has_no_editable_rows()
    {
        var layout = Layout("a\n\n\n\nb", false);
        Assert.All(Enumerable.Range(0, layout.LineCount), line => Assert.Null(layout.BlankOffset(line)));
        Assert.Equal(3, layout.LineCount);
    }

    [Theory]
    [InlineData("a\\\n", false, 3)]
    [InlineData("a +\n", true, 4)]
    public void Hard_break_at_end_has_a_caret_row(string source, bool asciidoc, int offset)
    {
        var layout = Layout(source, asciidoc: asciidoc);
        Assert.Equal(offset, layout.BlankOffset(1));
        Assert.Equal((1, 2), layout.PositionOf(offset));
    }

    [Theory]
    [InlineData("a  \n")]
    [InlineData("a\\\\\n")]
    public void Ordinary_spaces_and_escaped_backslashes_are_not_hard_breaks(string source)
    {
        var layout = Layout(source);
        Assert.DoesNotContain(Enumerable.Range(0, layout.LineCount), line => layout.BlankOffset(line) == source.Length);
    }

    [Theory]
    [InlineData("a\n\n\n\n- item")]
    [InlineData("a\n\n\n\n# heading")]
    [InlineData("a\n\n\n\n| h |\n| --- |\n| v |")]
    [InlineData("a\n\n\n\n```\ncode\n```")]
    [InlineData("- item\n\n\n\nb")]
    public void Block_prefixes_do_not_hide_blank_gaps(string source)
    {
        var layout = Layout(source);
        int offset = source.IndexOf('\n') + 2;
        Assert.Equal(offset, layout.BlankOffset(2));
        Assert.Equal((2, 2), layout.PositionOf(offset));
    }

    [Fact]
    public void Hidden_markup_in_the_gap_does_not_become_editable()
    {
        var layout = Layout("a\n\n[ref]: /target\n\n\n\nb");
        Assert.All(Enumerable.Range(0, layout.LineCount), line => Assert.Null(layout.BlankOffset(line)));
    }

    [Theory]
    [InlineData("\n", 2)]
    [InlineData("\r\n\r\n", 3)]
    public void Blank_only_document_maps_all_physical_line_starts(string source, int count)
    {
        var layout = Layout(source);
        Assert.Equal(count, layout.LineCount);
        for (int line = 0; line < count; line++)
        {
            int offset = line * (source[0] == '\r' ? 2 : 1);
            Assert.Equal(offset, layout.BlankOffset(line));
            Assert.Equal(offset, layout.OffsetAt(line, 2));
            Assert.Equal((line, 2), layout.PositionOf(offset));
            Assert.Equal(0, layout.BaseOffset(line));
            Assert.Equal(0, layout.ScrollWidthOf(line));
            Assert.Null(layout.FoldUnitAt(line));
        }
    }

    [Theory]
    [InlineData("a\n\n\n\n* item")]
    [InlineData("a\n\n\n\n== heading")]
    public void Asciidoc_gaps_before_prefixed_blocks_are_editable(string source)
    {
        var doc = Mdedit.Core.AsciidocSyntax.Instance.Parse(source, null, null);
        var layout = DocumentLayout.Build(doc, 80, new LayoutCache(), editable: true, asciidoc: true);
        Assert.Equal(3, layout.BlankOffset(2));
        Assert.Equal((2, 2), layout.PositionOf(3));
    }

    [Fact]
    public void Asciidoc_hard_break_uses_real_asciidoc_parser()
    {
        const string source = "a +\n";
        var doc = Mdedit.Core.AsciidocSyntax.Instance.Parse(source, null, null);
        var layout = DocumentLayout.Build(doc, 80, new LayoutCache(), editable: true, asciidoc: true);
        Assert.Equal(source.Length, layout.BlankOffset(1));
    }
    [Theory]
    [InlineData("a\n\n  \n\n# heading", 3, 2)]
    [InlineData("a\r\n\r\n  \r\n\r\n# heading", 5, 2)]
    [InlineData("a\n\n  ", 3, 2)]
    [InlineData("  ", 0, 0)]
    public void Whitespace_only_rows_map_each_space_and_the_caret_after_it(string source, int start, int line)
    {
        var layout = Layout(source);
        Assert.Equal(start + 2, layout.BlankOffset(line));
        for (int i = 0; i <= 2; i++)
        {
            Assert.Equal((line, 2 + i), layout.PositionOf(start + i));
            Assert.Equal(start + i, layout.OffsetAt(line, 2 + i));
        }
    }

}
