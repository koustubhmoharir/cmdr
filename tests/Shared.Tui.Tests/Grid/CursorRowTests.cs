using Shared.Tui.Grid;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Tests.Grid;

/// <summary>The cursor row's background: the order of the colours it is blended from, and the blend itself.</summary>
public sealed class CursorRowTests
{
    private static readonly Attribute DefaultNormal = new(Color.None, Color.None);

    [Fact]
    public void A_black_base_is_blended_halfway_toward_the_cursor_background()
    {
        // 0 + (0x26 - 0) * 50 / 100 = 19 = 0x13; 0 + (0x4F - 0) * 50 / 100 = 39 = 0x27; 0 + (0x78 - 0) * 50 / 100 = 60 = 0x3C.
        var defaults = new Attribute(new Color(0xAA, 0xAA, 0xAA), new Color(0x00, 0x00, 0x00));

        Assert.Equal(new Color(0x13, 0x27, 0x3C), CursorRow.For(DefaultNormal, defaults));
    }

    [Fact]
    public void A_white_base_is_blended_toward_the_cursor_background_with_the_division_truncated()
    {
        // 255 + (0x26 - 255) * 50 / 100 = 255 - 108 = 147 = 0x93; 255 + (0x4F - 255) * 50 / 100 = 255 - 88 = 167 = 0xA7;
        // 255 + (0x78 - 255) * 50 / 100 = 255 - 67 = 188 = 0xBC (the division truncates toward zero).
        var defaults = new Attribute(new Color(0x00, 0x00, 0x00), new Color(0xFF, 0xFF, 0xFF));

        Assert.Equal(new Color(0x93, 0xA7, 0xBC), CursorRow.For(DefaultNormal, defaults));
    }

    [Fact]
    public void The_terminal_defaults_are_preferred_to_explicit_normal_colours()
    {
        var normal = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0xFF, 0xFF, 0xFF));
        var defaults = new Attribute(new Color(0xAA, 0xAA, 0xAA), new Color(0x00, 0x00, 0x00));

        Assert.Equal(new Color(0x13, 0x27, 0x3C), CursorRow.For(normal, defaults));
    }

    [Fact]
    public void Defaults_with_a_default_coloured_foreground_are_not_used()
    {
        // The explicit normal background 0x20 gives 32 + (0x26 - 32) * 50 / 100 = 35 = 0x23; 32 + (0x4F - 32) * 50 / 100 = 55 = 0x37;
        // 32 + (0x78 - 32) * 50 / 100 = 76 = 0x4C.
        var normal = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x20, 0x20, 0x20));
        var defaults = new Attribute(Color.None, new Color(0x00, 0x00, 0x00));

        Assert.Equal(new Color(0x23, 0x37, 0x4C), CursorRow.For(normal, defaults));
    }

    [Fact]
    public void Explicit_normal_colours_are_used_when_the_defaults_are_unknown()
    {
        var normal = new Attribute(new Color(0xFF, 0xFF, 0xFF), new Color(0x20, 0x20, 0x20));

        Assert.Equal(new Color(0x23, 0x37, 0x4C), CursorRow.For(normal, null));
    }

    [Fact]
    public void Unknown_defaults_and_a_default_coloured_normal_give_the_fallback_base_blended()
    {
        // The fallback base 0x1E = 30 gives 30 + (0x26 - 30) * 50 / 100 = 34 = 0x22; 30 + (0x4F - 30) * 50 / 100 = 54 = 0x36;
        // 30 + (0x78 - 30) * 50 / 100 = 75 = 0x4B.
        Assert.Equal(new Color(0x22, 0x36, 0x4B), CursorRow.For(DefaultNormal, null));
    }
}
