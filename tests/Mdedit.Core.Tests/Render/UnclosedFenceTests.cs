using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Render;

public class UnclosedFenceTests
{
    [Theory]
    [InlineData("```", "```")]
    [InlineData("a\n\n~~~c", "~~~c")]
    [InlineData("> ```", "```")]
    [InlineData("```\ncode", "```\ncode")]
    [InlineData("```\r\none\r\n\r\ntwo", "```\r\none\r\n\r\ntwo")]
    [InlineData("```\ncode\n```\n\nb", "```\ncode\n```")]
    public void A_code_block_covers_its_fence_and_its_lines(string text, string source)
    {
        RenderDocument document = RenderDocument.Parse(text);
        RenderBlock block = Assert.Single(document.Blocks, b => b.Kind == BlockKind.Code);
        Assert.Equal(source, text[block.Start..block.End]);
        Assert.True(DocumentLayout.Build(document, 60, new LayoutCache(), editable: true).LineCount > 0);
    }
}
