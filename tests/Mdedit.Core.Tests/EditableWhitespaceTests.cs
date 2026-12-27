using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests;

public sealed class EditableWhitespaceTests
{
    public static IEnumerable<object[]> ParagraphEndCases()
    {
        foreach (bool asciidoc in new[] { false, true })
        foreach (string newline in new[] { "\n", "\r\n" })
        foreach (int breaks in new[] { 2, 3, 4, 6 })
        foreach ((string paragraph, string lastGlyph, int glyphWidth, int width) in new[]
        {
            ("short text", "t", 1, 80),
            ("a paragraph that wraps before e\u0301", "e\u0301", 1, 16),
            ("a paragraph that wraps before 界", "界", 2, 16),
        })
            yield return new object[] { asciidoc, newline, breaks, paragraph, lastGlyph, glyphWidth, width };
    }

    [Theory]
    [InlineData(false, "o \nt", "o  t")]
    [InlineData(true, "o \nt", "o  t")]
    [InlineData(false, "o \r\nt", "o  t")]
    [InlineData(true, "*o* \r\nt", "o  t")]
    [InlineData(true, "o  \np \nt", "o   p  t")]
    public void Spaces_before_a_soft_line_break_are_shown(bool asciidoc, string source, string shown)
    {
        RenderDocument document = asciidoc ? AsciidocSyntax.Instance.Parse(source) : RenderDocument.Parse(source);
        RenderDocument projected = EditableWhitespace.Project(document, markdown: !asciidoc);
        Assert.Equal(shown, string.Concat(projected.Blocks[0].Runs.SelectMany(run => run.Cells).Select(cell => cell.Text)));
        DocumentLayout layout = DocumentLayout.Build(projected, 40, new LayoutCache(), editable: true, asciidoc: asciidoc);
        int end = source.IndexOfAny(['\r', '\n']);
        var space = layout.PositionOf(end - 1);
        Assert.Equal((space.Line, space.Column + 1), layout.PositionOf(end));
    }

    [Theory]
    [MemberData(nameof(ParagraphEndCases))]
    public void Paragraph_end_stays_after_its_last_glyph_before_blank_lines_and_heading(
        bool asciidoc, string newline, int breaks, string paragraph, string lastGlyph, int glyphWidth, int width)
    {
        string heading = asciidoc ? "= Heading" : "# Heading";
        string source = paragraph + string.Concat(Enumerable.Repeat(newline, breaks)) + heading;
        RenderDocument document = asciidoc ? AsciidocSyntax.Instance.Parse(source) : RenderDocument.Parse(source);
        DocumentLayout layout = DocumentLayout.Build(EditableWhitespace.Project(document), width, new LayoutCache(), editable: true);

        var glyph = layout.PositionOf(paragraph.Length - lastGlyph.Length);
        var end = layout.PositionOf(paragraph.Length);
        if (width < 80) Assert.True(glyph.Line > 0);
        Assert.Equal((glyph.Line, glyph.Column + glyphWidth), end);
        Assert.Equal(paragraph.Length, layout.OffsetAt(end.Line, end.Column));
    }

    [Theory]
    [InlineData("word  ", 4, 6)]
    [InlineData("word   \n\n# Heading", 4, 7)]
    [InlineData("word  \r\n\r\n# Heading", 4, 6)]
    [InlineData("- word   \n\n# Heading", 6, 9)]
    [InlineData("# Heading  \n\ntext", 9, 11)]
    public void Trailing_spaces_and_caret_remain_on_the_content_line(string source, int start, int end)
    {
        RenderDocument original = RenderDocument.Parse(source);
        var offsets = new HashSet<int>();
        RenderDocument projected = EditableWhitespace.Project(original, offsets);
        Assert.Equal(source, projected.Text);
        DocumentLayout layout = DocumentLayout.Build(projected, 80, new LayoutCache(), editable: true);
        var initial = layout.PositionOf(start);
        for (int offset = start; offset <= end; offset++)
        {
            var position = layout.PositionOf(offset);
            Assert.Equal(initial.Line, position.Line);
            Assert.Equal(initial.Column + offset - start, position.Column);
        }
        foreach (int offset in offsets) Assert.Equal(' ', source[offset]);
        Assert.Equal(source, original.Text);
    }

    [Fact]
    public void Leading_spaces_are_projected_once()
    {
        const string source = "  word";
        RenderDocument original = RenderDocument.Parse(source);
        var offsets = new HashSet<int>();
        RenderDocument projected = EditableWhitespace.Project(original, offsets);
        Assert.Equal(new[] { 0, 1 }, offsets.Order());
        Assert.Equal(original.Blocks[0].Runs[0].Cells.Length + 2, projected.Blocks[0].Runs[0].Cells.Length);
    }

    [Fact]
    public void Two_spaces_before_blank_are_not_a_hard_break()
    {
        const string source = "word  \n\n# Heading";
        RenderDocument projected = EditableWhitespace.Project(RenderDocument.Parse(source));
        DocumentLayout layout = DocumentLayout.Build(projected, 80, new LayoutCache(), editable: true);
        Assert.Equal(layout.PositionOf(4).Line, layout.PositionOf(6).Line);
        Assert.Null(layout.BlankOffset(1));
    }
}
