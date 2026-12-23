using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>Shared appearance of a striped list row and its cursor.</summary>
public static class ListRowStyle
{
    public static Color Band(int row, Color background, Color stripe) => row % 2 == 1 ? stripe : background;
    public static TextStyle Weight(bool isCursor) => isCursor ? TextStyle.Bold : TextStyle.None;
    public static string Gutter(bool isCursor) => isCursor ? ">" : " ";

    public static Attribute Name(bool isCursor, bool marked, bool focused, Color band, TextStyle rowStyle, Color name)
    {
        bool focusedCursor = isCursor && focused;
        return focusedCursor || marked
            ? SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: !focusedCursor)
            : new Attribute(name, band, rowStyle);
    }
}
