using Mdedit.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Rendering;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tests;

[Collection("Terminal GUI")]
public sealed class MarkdownSourceTests
{
    [Fact]
    public void Displayed_characters_combine_nested_styles_and_dim_delimiters()
    {
        using var editor = new SourceEditor { Text = "# **bold *both* and `code`** [link](url)" };
        var transformer = editor.LineTransformers.OfType<MarkdownSourceTransformer>().Single();
        var line = new CellVisualLine(editor.Buffer.GetLineByNumber(1));
        var normal = new Attribute(ColorName16.White, ColorName16.Black);
        for (int i = 0; i < editor.Text.Length; i++)
            line.AddElement(new TextRunElement(i, 1, i, editor.Text.Substring(i, 1), normal));
        transformer.Transform(line);

        Attribute At(string text) => line.Elements[editor.Text.IndexOf(text, StringComparison.Ordinal)].Attribute;
        Assert.True(At("#").Style.HasFlag(TextStyle.Faint));
        Assert.True(At("bold").Style.HasFlag(TextStyle.Bold));
        Assert.True(At("both").Style.HasFlag(TextStyle.Bold | TextStyle.Italic));
        Assert.Equal(MdColors.CodeText, At("code").Foreground);
        Assert.Equal(MdColors.Link, At("link").Foreground);
        Assert.True(At("link").Style.HasFlag(TextStyle.Underline));
        Assert.True(At("url").Style.HasFlag(TextStyle.Faint));
    }
}

public sealed partial class MainWindowTests
{
    [Fact]
    public void MarkdownSource_styles_are_visible_on_screen()
    {
        var file = Opened("notes.md", "# **bold *both* and `code`** [link](url)\n");
        TerminalScreen screen = Run(file, 80, 12, (_, window) => window.NewKeyDownEvent(Terminal.Gui.Input.Key.E.WithAlt)).Screens[^1];
        Assert.True(screen.At("bold").Style.HasFlag(TextStyle.Bold));
        Assert.True(screen.At("both").Style.HasFlag(TextStyle.Bold | TextStyle.Italic));
        Assert.Equal(MdColors.CodeText, screen.At("code").Foreground);
        Assert.Equal(MdColors.CodeBackground, screen.At("code").Background);
        Assert.Equal(MdColors.Link, screen.At("link").Foreground);
        Assert.True(screen.At("url").Style.HasFlag(TextStyle.Faint));
    }
}
