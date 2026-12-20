using Mdedit.Core.Render;

namespace Mdedit.Core.Tests.Render;

public class ReadingWidthTests
{
    [Fact]
    public void Tables_use_the_full_viewport_and_code_obeys_the_reading_width()
    {
        string text = new string('x', 125);
        var table = RenderDocument.Parse($"| Item |\n| ---- |\n| {text} |");
        var cache = new LayoutCache();
        var wide = DocumentLayout.Build(table, 180, cache);
        var capped = DocumentLayout.Build(table, 180, cache, readingWidth: 80);
        Assert.Equal(wide.LineCount, capped.LineCount);
        Assert.All(Enumerable.Range(0, capped.LineCount), line => Assert.Equal(0, capped.ScrollWidthOf(line)));

        var code = RenderDocument.Parse($"~~~\n{text}\n~~~");
        var wrapped = DocumentLayout.Build(code, 180, cache, readingWidth: 100);
        var full = DocumentLayout.Build(code, 180, cache, readingWidth: 100, wrapCode: false);
        Assert.Equal(full.LineCount + 1, wrapped.LineCount);
    }

    [Fact]
    public void ProseWrapsAtReadingWidth()
    {
        var doc = RenderDocument.Parse(new string('a', 150));
        var layout = DocumentLayout.Build(doc, 200, new LayoutCache(), readingWidth: 100);
        Assert.True(layout.LineCount > 1);
    }

    [Fact]
    public void UnwrappedCodeScrollsAtViewportWidth()
    {
        var doc = RenderDocument.Parse("```\n" + new string('a', 150) + "\n```\n");
        var cache = new LayoutCache();
        var layout = DocumentLayout.Build(doc, 120, cache, readingWidth: 80, wrapCode: false);
        Assert.Contains(Enumerable.Range(0, layout.LineCount), line => layout.ScrollWidthOf(line) > 0);
        var wider = DocumentLayout.Build(doc, 200, cache, readingWidth: 80, wrapCode: false);
        Assert.All(Enumerable.Range(0, wider.LineCount), line => Assert.Equal(0, wider.ScrollWidthOf(line)));
    }
}
