using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The colors of search highlights. The active match stands out from the
/// other matches by its color. Both keep the style of the attribute they replace, except Reverse, which would hide the highlight.
/// </summary>
public static class SearchColors
{
    // Not a named colour: the driver sends named colours as RGB, where Cyan is a full #00FFFF that outshines the active match's yellow.
    private static readonly Color MatchBackground = new(0x5F, 0xA8, 0xA8);

    /// <summary>
    /// A cell of a match that is not the active one: black on a muted cyan, keeping the style of <paramref name="attr"/> without Reverse.
    /// </summary>
    public static Attribute Match(Attribute attr) =>
        new(ColorName16.Black, MatchBackground, WithoutReverse(attr));

    /// <summary>
    /// A cell of the active match: black on bright yellow, keeping the style of <paramref name="attr"/> without Reverse.
    /// </summary>
    public static Attribute Active(Attribute attr) =>
        new(ColorName16.Black, ColorName16.BrightYellow, WithoutReverse(attr));

    private static TextStyle WithoutReverse(Attribute attr) => attr.Style & ~TextStyle.Reverse;
}
