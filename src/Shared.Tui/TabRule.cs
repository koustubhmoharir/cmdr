using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The rule under a tab row: a full-width line of <c>─</c> that separates the row's tabs (and the selector or menu title before them) from the
/// content below. It is drawn in <see cref="BarColors.TargetBackground"/> on the window's normal background, not on the bar background, so it
/// reads as a line rather than as a second bar. The row cannot take the focus and handles no mouse event, so clicks on it do nothing.
/// </summary>
public sealed class TabRule : View
{
    private const char Glyph = '─';

    /// <summary>Creates the rule. It has no text and takes the focus never.</summary>
    public TabRule()
    {
        CanFocus = false;
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        // The background is the window's normal one, read from the theme's role, so the line follows the terminal the way the panes do.
        Attribute rule = new(BarColors.TargetBackground, GetAttributeForRole(VisualRole.Normal).Background);
        SetAttribute(rule);
        Move(0, 0);
        AddStr(new string(Glyph, Math.Max(0, Viewport.Width)));
        return true;
    }
}
