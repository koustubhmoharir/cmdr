using Shared.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests;

public sealed class SelectionColorsTests
{
    private static readonly Color White = new(0xFF, 0xFF, 0xFF);
    private static readonly Color Black = new(0x00, 0x00, 0x00);

    [Fact]
    public void Selection_resolves_the_text_color_before_inverting_or_dimming_it()
    {
        Attribute text = new(Color.None, Color.None, TextStyle.Bold);
        Color reported = new(0xCF, 0xDC, 0xEA);
        Attribute defaults = new(reported, Black);

        Assert.Equal(SelectionColors.OnOwnColor(reported, TextStyle.Bold, true),
            SelectionColors.OnOwnColor(text, defaults, true));
        Assert.Equal(White, SelectionColors.OnOwnColor(text with { Foreground = White }, defaults, false).Background);
        Assert.Equal(Black, SelectionColors.OnOwnColor(text with { Background = White }, null, false).Background);
        Assert.Equal(White, SelectionColors.OnOwnColor(text, null, false).Background);
    }

    [Fact]
    public void OnOwnColor_on_a_light_name_color_has_black_text_on_that_color()
    {
        Attribute selected = SelectionColors.OnOwnColor(new Color(0xE8, 0xD8, 0xB0), TextStyle.None, dimmed: false);

        Assert.Equal(new Color(0xE8, 0xD8, 0xB0), selected.Background);
        Assert.Equal(Black, selected.Foreground);
    }

    [Fact]
    public void OnOwnColor_on_a_dark_name_color_has_white_text_on_that_color()
    {
        Attribute selected = SelectionColors.OnOwnColor(new Color(0x1F, 0x5F, 0xAF), TextStyle.None, dimmed: false);

        Assert.Equal(new Color(0x1F, 0x5F, 0xAF), selected.Background);
        Assert.Equal(White, selected.Foreground);
    }

    [Fact]
    public void OnOwnColor_dimmed_mixes_the_background_halfway_with_black_and_uses_light_gray_where_white_would_be_picked()
    {
        // E8D8B0 halved is (116, 108, 88), where white reads better than black.
        Attribute selected = SelectionColors.OnOwnColor(new Color(0xE8, 0xD8, 0xB0), TextStyle.None, dimmed: true);

        Assert.Equal(new Color(116, 108, 88), selected.Background);
        Assert.Equal(new Color(0xC0, 0xC0, 0xC0), selected.Foreground);
    }

    [Fact]
    public void OnOwnColor_dimmed_keeps_black_text_where_black_reads_better()
    {
        // White halved is (128, 128, 128), where black reads better than white.
        Attribute selected = SelectionColors.OnOwnColor(White, TextStyle.None, dimmed: true);

        Assert.Equal(new Color(128, 128, 128), selected.Background);
        Assert.Equal(Black, selected.Foreground);
    }

    [Fact]
    public void OnOwnColor_keeps_the_style_and_adds_no_faint()
    {
        Attribute selected = SelectionColors.OnOwnColor(new Color(0xD6, 0x70, 0xD6), TextStyle.Bold, dimmed: true);

        Assert.Equal(TextStyle.Bold, selected.Style);
    }
}
