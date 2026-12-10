using Shared.Tui;
using Terminal.Gui.Drawing;

namespace Shared.Tui.Tests;

public sealed class ColorContrastTests
{
    private static readonly Color White = new(0xFF, 0xFF, 0xFF);
    private static readonly Color Black = new(0x00, 0x00, 0x00);
    private static readonly Color NormalForeground = new(0x12, 0x34, 0x56);

    // The bright and dark variants of the warning status.
    private static readonly Color Bright = new(0xE5, 0xA5, 0x0A);
    private static readonly Color Dark = new(0x8A, 0x5A, 0x00);

    [Fact]
    public void Contrast_of_black_and_white_is_21()
    {
        Assert.Equal(21.0, ColorContrast.ContrastRatio(White, Black), 2);
    }

    [Fact]
    public void Contrast_of_a_color_with_itself_is_1()
    {
        Assert.Equal(1.0, ColorContrast.ContrastRatio(NormalForeground, NormalForeground), 6);
    }

    [Fact]
    public void Contrast_is_symmetric()
    {
        Color other = new(0x10, 0x7C, 0x10);
        Assert.Equal(
            ColorContrast.ContrastRatio(other, White),
            ColorContrast.ContrastRatio(White, other),
            6);
    }

    [Fact]
    public void Pick_on_black_is_the_bright_color()
    {
        Assert.Equal(Bright, ColorContrast.Pick(Bright, Dark, Black));
    }

    [Fact]
    public void Pick_on_white_is_the_dark_color()
    {
        Assert.Equal(Dark, ColorContrast.Pick(Bright, Dark, White));
    }

    [Fact]
    public void Pick_on_the_terminal_default_background_is_the_bright_color()
    {
        Assert.Equal(Bright, ColorContrast.Pick(Bright, Dark, Color.None));
    }

    [Fact]
    public void Pick_on_an_unset_background_is_the_bright_color_even_where_the_dark_one_would_contrast_more()
    {
        // On white the dark color contrasts more, so only the unset background explains the bright color.
        Assert.Equal(Bright, ColorContrast.Pick(Bright, Dark, default));
    }

    [Fact]
    public void Pick_on_a_tie_is_the_bright_color()
    {
        var same = new Color(0x40, 0x40, 0x40);

        Assert.Equal(same, ColorContrast.Pick(same, same, Black));
        Assert.Equal(same, ColorContrast.Pick(same, same, White));
    }
}
