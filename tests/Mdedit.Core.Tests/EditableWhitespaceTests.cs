using Mdedit.Core.Editing;
using Mdedit.Core.Render;

namespace Mdedit.Core.Tests;

public sealed class EditableWhitespaceTests
{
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
