using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Rendering;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tests;

[Collection("Terminal GUI")]
public sealed class AsciidocSourceTests
{
    [Fact]
    public void Parsed_styles_combine_and_markers_are_dimmed()
    {
        const string source = "= *bold _both_ and `code`* [.red]#red# link:https://example.com[label]";
        using var editor = new SourceEditor(SyntaxHighlighting.Asciidoc) { Text = source };
        var transformer = editor.LineTransformers.OfType<AsciidocSourceTransformer>().Single();
        CellVisualLine Line()
        {
            var line = new CellVisualLine(editor.Buffer.GetLineByNumber(1));
            var normal = new Attribute(ColorName16.White, ColorName16.Black);
            for (int i = 0; i < editor.Text.Length; i++)
                line.AddElement(new TextRunElement(i, 1, i, editor.Text.Substring(i, 1), normal));
            transformer.Transform(line);
            return line;
        }
        var line = Line();
        Attribute At(string text) => line.Elements[editor.Text.IndexOf(text, StringComparison.Ordinal)].Attribute;
        Assert.True(At("=").Style.HasFlag(TextStyle.Faint));
        Assert.True(At("bold").Style.HasFlag(TextStyle.Bold));
        Assert.True(At("both").Style.HasFlag(TextStyle.Bold | TextStyle.Italic));
        Assert.Equal(MdColors.CodeText, At("code").Foreground);
        Assert.Equal(MdColors.CodeBackground, At("code").Background);
        Assert.Equal(AsciidocPalette.Combination("red").Background, At("red#").Background);
        Assert.True(At("[.red]").Style.HasFlag(TextStyle.Faint));
        Assert.Equal(MdColors.Link, At("label").Foreground);
        Assert.True(At("label").Style.HasFlag(TextStyle.Underline));
        Assert.True(At("https").Style.HasFlag(TextStyle.Faint));

        editor.Text = "plain";
        line = Line();
        Assert.False(line.Elements[0].Attribute.Style.HasFlag(TextStyle.Bold));
    }

    [Fact]
    public void Listing_uses_code_tokens_when_a_grammar_is_available()
    {
        const string source = "[source,csharp]\n----\nvar value = 123;\n----";
        if (TextMateColorizer.Shared.Colorize("var value = 123;", "csharp") is null) return;
        using var editor = new SourceEditor(SyntaxHighlighting.Asciidoc) { Text = source };
        var transformer = editor.LineTransformers.OfType<AsciidocSourceTransformer>().Single();
        var line = new CellVisualLine(editor.Buffer.GetLineByNumber(3));
        int start = source.IndexOf("var", StringComparison.Ordinal);
        var normal = new Attribute(ColorName16.White, ColorName16.Black);
        for (int i = 0; i < "var value = 123;".Length; i++)
            line.AddElement(new TextRunElement(start + i, 1, i, source.Substring(start + i, 1), normal));
        transformer.Transform(line);
        Assert.Equal(MdColors.TokenNumber, line.Elements[12].Attribute.Foreground);
    }
}
