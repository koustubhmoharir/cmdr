using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cmdr.Tui;

/// <summary>
/// The one-column line between the list and the details pane: <c>│</c>, with <c>┬</c> on its first row, where it meets the headers of the
/// two panes. It is drawn in the colour of the headers' rules, and it takes no focus or input.
/// </summary>
internal sealed class PaneDivider : View
{
    /// <summary>Creates the divider. It has no content of its own: its height is set by the controller's layout.</summary>
    public PaneDivider()
    {
        CanFocus = false;
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int height = Viewport.Height;
        if (height <= 0)
        {
            return true;
        }

        Attribute rule = GetAttributeForRole(VisualRole.Normal);
        SetAttribute(rule);
        for (int row = 0; row < height; row++)
        {
            Move(0, row);
            AddStr(row == 0 ? "┬" : "│");
        }

        return true;
    }
}
