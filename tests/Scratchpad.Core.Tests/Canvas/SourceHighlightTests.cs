using Mdedit.Core.Render;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class SourceHighlightTests
{
    [Fact]
    public void Source_keeps_layout_and_highlights_content()
    {
        foreach (FormattedKind kind in Enum.GetValues<FormattedKind>())
        {
            const string text = "*bold* _italics_ `code` [.red]#red#";
            var formatted = new FormattedText("", null, null);
            TextRows expected = TextRows.Source(text, 9);
            TextRows actual = formatted.Source(kind, text, 9);

            Assert.Equal(expected.Count, actual.Count);
            for (int row = 0; row < expected.Count; row++)
            {
                Assert.Equal(expected.Rows[row].Width, actual.Rows[row].Width);
                Assert.Equal(expected.Rows[row].Glyphs.Select(g => (g.Text, g.Width, g.Offset)),
                    actual.Rows[row].Glyphs.Select(g => (g.Text, g.Width, g.Offset)));
            }

            Glyph[] glyphs = actual.Rows.SelectMany(r => r.Glyphs).ToArray();
            Glyph At(int offset) => glyphs.First(g => g.Offset == offset);
            Assert.Equal(InlineStyle.None, At(0).Style.Inline);
            Assert.Equal(InlineStyle.Strong, At(1).Style.Inline);
            Assert.Equal(InlineStyle.None, At(5).Style.Inline);
            Assert.Equal(InlineStyle.Emphasis, At(text.IndexOf("italics", StringComparison.Ordinal)).Style.Inline);
            Assert.Equal(InlineStyle.Code, At(text.IndexOf("code", StringComparison.Ordinal)).Style.Inline);
            Assert.Equal("red", At(text.LastIndexOf("red", StringComparison.Ordinal)).Color);
            Assert.Null(At(text.IndexOf("[.red]", StringComparison.Ordinal)).Color);
            Assert.Equal(InlineStyle.None, At(text.Length).Style.Inline);
            Assert.Equal(1, formatted.ParseCount);
            formatted.Source(kind, text, 4);
            Assert.Equal(1, formatted.ParseCount);
        }
    }

    [Fact]
    public void Nested_styles_combine_and_inner_color_wins()
    {
        const string text = "[.red]##outer [.blue]#*inner*# end##";
        var formatted = new FormattedText("", null, null);
        Glyph[] glyphs = formatted.Source(FormattedKind.Block, text, 100).Rows.SelectMany(r => r.Glyphs).ToArray();
        Glyph outer = glyphs.First(g => g.Offset == text.IndexOf("outer", StringComparison.Ordinal));
        Glyph inner = glyphs.First(g => g.Offset == text.IndexOf("inner", StringComparison.Ordinal));
        Assert.Equal("red", outer.Color);
        Assert.Equal("blue", inner.Color);
        Assert.Equal(InlineStyle.Strong, inner.Style.Inline);
    }

    [Fact]
    public void Body_uses_source_highlighting_only_at_the_selected_place()
    {
        var formatted = new FormattedText("", null, null);
        ListBlock block = List(0, 0, (0, "*one*"), (0, "*two*"));
        BlockBody body = BlockBody.Lay(block, formatted, TextPlace.Item(0));
        Assert.Equal("*", body.Items[0].Rows.Rows[0].Glyphs[0].Text);
        Assert.Equal(InlineStyle.Strong, body.Items[0].Rows.Rows[0].Glyphs[1].Style.Inline);
        Assert.Equal("t", body.Items[1].Rows.Rows[0].Glyphs[0].Text);
    }
}
