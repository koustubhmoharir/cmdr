using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tests;

public sealed class TreeColorsTests
{
    [Fact]
    public void Xml_names_use_muted_colors_and_values_keep_their_color()
    {
        var normal = new Attribute(ColorName16.White, ColorName16.Black);
        Assert.Equal(new Color(0x7F, 0xA6, 0xC9), TreeColors.For(StyleKind.ElementName, normal, normal.Background).Foreground);
        Assert.Equal(new Color(0xC2, 0xA4, 0x77), TreeColors.For(StyleKind.AttributeName, normal, normal.Background).Foreground);
        Assert.Equal(new Color(0x98, 0xC3, 0x79), TreeColors.For(StyleKind.AttributeValue, normal, normal.Background).Foreground);
    }
}
