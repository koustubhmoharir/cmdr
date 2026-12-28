using Terminal.Gui.Drawing;
using CellAttribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The mark of the caret's row in a gutter, so that the row the caret is on can be found without the text moving: a background of its own on the
/// columns of the line number, or on the column of the fold glyphs when the line numbers are hidden. Every gutter of the applications uses it.
/// </summary>
public static class CurrentLineMark
{
    /// <summary>The attribute of the marked columns: white on the blue of a selected row, which reads on a dark and on a light background.</summary>
    public static CellAttribute Attribute { get; } = new(new Color(0xFF, 0xFF, 0xFF), new Color(0x26, 0x4F, 0x78));
}
