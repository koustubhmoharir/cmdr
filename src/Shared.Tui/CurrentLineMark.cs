using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The mark of the caret's row in a gutter: a bar in the blank column after the line numbers, or in the fold gutter's when there are no
/// numbers, so that the row the caret is on can be found without the text moving. Every gutter of the applications draws it with this glyph
/// and colour.
/// </summary>
public static class CurrentLineMark
{
    /// <summary>The glyph of the mark: a left half block, which fills the left half of its cell.</summary>
    public const char Glyph = '▌';

    /// <summary>
    /// The attribute of the mark on a cell of the gutter: bright yellow on the background of <paramref name="normal"/>, which is the normal
    /// attribute of the view. Reverse is left out, as it would invert the bar into a block.
    /// </summary>
    /// <param name="normal">The normal attribute of the view that draws the gutter.</param>
    public static Attribute Of(Attribute normal) =>
        new(ColorName16.BrightYellow, normal.Background, normal.Style & ~TextStyle.Reverse);
}
