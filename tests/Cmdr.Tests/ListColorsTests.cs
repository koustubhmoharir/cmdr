using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cmdr.Tests;

/// <summary>
/// The colors of the command list's names and details: each named color picks its bright variant on a dark or unknown background and
/// its dark variant on a white one; the dimmed look mixes the foreground halfway with the background, or adds faint on an unknown one;
/// the status colors are unchanged.
/// </summary>
public sealed class ListColorsTests
{
    private static readonly Color White = new(0xFF, 0xFF, 0xFF);
    private static readonly Color Black = new(0x00, 0x00, 0x00);

    public static TheoryData<Func<Color, Color>, Color> BrightVariants() => new()
    {
        { ListColors.GroupName, new Color(0x5C, 0x9C, 0xF5) },
        { ListColors.ExclusiveGroupName, new Color(0xD6, 0x70, 0xD6) },
        { ListColors.CommandName, new Color(0xE8, 0xD8, 0xB0) },
        { ListColors.Time, new Color(0x8F, 0xA3, 0xB8) },
        { ListColors.Duration, new Color(0xB9, 0xA6, 0xE8) },
    };

    public static TheoryData<Func<Color, Color>, Color> DarkVariants() => new()
    {
        { ListColors.GroupName, new Color(0x1F, 0x5F, 0xAF) },
        { ListColors.ExclusiveGroupName, new Color(0x8B, 0x2D, 0x8B) },
        { ListColors.CommandName, new Color(0x6B, 0x5A, 0x2E) },
        { ListColors.Time, new Color(0x4F, 0x62, 0x75) },
        { ListColors.Duration, new Color(0x5E, 0x4B, 0x9C) },
    };

    [Theory]
    [MemberData(nameof(BrightVariants))]
    public void Named_color_picks_bright_on_the_terminal_default(Func<Color, Color> color, Color bright)
    {
        Assert.Equal(bright, color(Color.None));
    }

    [Theory]
    [MemberData(nameof(BrightVariants))]
    public void Named_color_picks_bright_on_black(Func<Color, Color> color, Color bright)
    {
        Assert.Equal(bright, color(Black));
    }

    [Theory]
    [MemberData(nameof(DarkVariants))]
    public void Named_color_picks_dark_on_white(Func<Color, Color> color, Color dark)
    {
        Assert.Equal(dark, color(White));
    }

    [Fact]
    public void Dim_mixes_the_foreground_halfway_with_the_background_per_channel_rounded()
    {
        // (200 + 0) / 2 = 100, (100 + 50) / 2 = 75, (51 + 101) / 2 = 76.
        var attr = new Attribute(new Color(200, 100, 51), new Color(0, 50, 101), TextStyle.Bold);

        Attribute dimmed = ListColors.Dim(attr);

        Assert.Equal(new Color(100, 75, 76), dimmed.Foreground);
        Assert.Equal(new Color(0, 50, 101), dimmed.Background);
        Assert.Equal(TextStyle.Bold, dimmed.Style);
    }

    [Fact]
    public void Dim_rounds_a_half_up_channel_away_from_zero()
    {
        // (255 + 0) / 2 = 127.5, which rounds to 128.
        var attr = new Attribute(new Color(255, 255, 255), Black, TextStyle.None);

        Assert.Equal(new Color(128, 128, 128), ListColors.Dim(attr).Foreground);
    }

    [Fact]
    public void Dim_on_an_unknown_background_adds_faint_and_keeps_the_colors()
    {
        var attr = new Attribute(new Color(200, 100, 51), Color.None, TextStyle.Bold);

        Attribute dimmed = ListColors.Dim(attr);

        Assert.Equal(new Color(200, 100, 51), dimmed.Foreground);
        Assert.Equal(Color.None, dimmed.Background);
        Assert.True((dimmed.Style & TextStyle.Faint) != 0, "the style is not faint");
        Assert.True((dimmed.Style & TextStyle.Bold) != 0, "the style lost its bold");
    }

    [Fact]
    public void Selected_on_a_light_name_color_has_black_text_on_that_color()
    {
        Attribute selected = ListColors.Selected(new Color(0xE8, 0xD8, 0xB0), TextStyle.None, blocked: false);

        Assert.Equal(new Color(0xE8, 0xD8, 0xB0), selected.Background);
        Assert.Equal(Black, selected.Foreground);
    }

    [Fact]
    public void Selected_on_a_dark_name_color_has_white_text_on_that_color()
    {
        Attribute selected = ListColors.Selected(new Color(0x1F, 0x5F, 0xAF), TextStyle.None, blocked: false);

        Assert.Equal(new Color(0x1F, 0x5F, 0xAF), selected.Background);
        Assert.Equal(White, selected.Foreground);
    }

    [Fact]
    public void Selected_blocked_mixes_the_background_halfway_with_black_and_uses_light_gray_where_white_would_be_picked()
    {
        // E8D8B0 halved is (116, 108, 88), where white reads better than black.
        Attribute selected = ListColors.Selected(new Color(0xE8, 0xD8, 0xB0), TextStyle.None, blocked: true);

        Assert.Equal(new Color(116, 108, 88), selected.Background);
        Assert.Equal(new Color(0xC0, 0xC0, 0xC0), selected.Foreground);
    }

    [Fact]
    public void Selected_blocked_keeps_black_text_where_black_reads_better()
    {
        // White halved is (128, 128, 128), where black reads better than white.
        Attribute selected = ListColors.Selected(White, TextStyle.None, blocked: true);

        Assert.Equal(new Color(128, 128, 128), selected.Background);
        Assert.Equal(Black, selected.Foreground);
    }

    [Fact]
    public void Selected_keeps_the_style_and_adds_no_faint()
    {
        Attribute selected = ListColors.Selected(new Color(0xD6, 0x70, 0xD6), TextStyle.Bold, blocked: true);

        Assert.Equal(TextStyle.Bold, selected.Style);
    }

    [Fact]
    public void Status_color_of_a_kind_on_black_is_still_its_bright_variant()
    {
        Assert.Equal(new Color(ColorName16.BrightYellow), StatusColors.For(StatusKind.Running, Black, White));
    }

    [Fact]
    public void Warning_color_on_white_is_still_its_dark_variant()
    {
        Assert.Equal(new Color(0x8A, 0x5A, 0x00), StatusColors.For(StatusKind.Warning, White, Black));
    }

    [Fact]
    public void Kind_without_a_color_keeps_the_normal_foreground()
    {
        var normal = new Color(0x12, 0x34, 0x56);

        Assert.Equal(normal, StatusColors.For(StatusKind.Idle, Black, normal));
    }
}
