using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The mark of the caret's row in a gutter, so that the row the caret is on can be found without the text moving. With line numbers, the
/// columns of the number have a background of their own (<see cref="Number"/>). Without them, a bar is drawn in the blank column of the fold
/// gutter (<see cref="Glyph"/>). Every gutter of the applications draws it with these colours.
/// </summary>
public static class CurrentLineMark
{
    /// <summary>The glyph of the bar: a left half block, which fills the left half of its cell.</summary>
    public const char Glyph = '▌';

    /// <summary>
    /// The attribute of the columns of the line number on the caret's row: white on the blue of a selected row, which reads on a dark and on a
    /// light background.
    /// </summary>
    public static Attribute Number { get; } = new(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78));

    /// <summary>
    /// The attribute of the bar on a cell of the gutter: bright yellow on the background of <paramref name="normal"/>, which is the normal
    /// attribute of the view. Reverse is left out, as it would invert the bar into a block.
    /// </summary>
    /// <param name="normal">The normal attribute of the view that draws the gutter.</param>
    public static Attribute Of(Attribute normal) =>
        new(ColorName16.BrightYellow, normal.Background, normal.Style & ~TextStyle.Reverse);
}
