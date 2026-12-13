using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>
/// The status of the file job, at the right end of the tab row. It is drawn in the bar colours, or in the selected tab's colours when the user is
/// asked something or has problems to see. A left click raises <see cref="Clicked"/>. The row cannot take the focus.
/// </summary>
internal sealed class JobStatusView : View
{
    private static readonly Attribute Plain = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute Emphasis = new(TabBar.SelectedText, TabBar.SelectedBackground, TextStyle.Bold);

    private string _text = string.Empty;
    private bool _emphasis;

    /// <summary>Creates the view. It shows nothing until <see cref="Show"/> is called.</summary>
    public JobStatusView()
    {
        CanFocus = false;
    }

    /// <summary>Raised when the user clicks the status.</summary>
    public event Action? Clicked;

    /// <summary>Shows the text, with a space at each side, and whether it is drawn to stand out.</summary>
    /// <param name="text">The status text, without the spaces.</param>
    /// <param name="emphasis">Whether the user is asked something or has problems to see.</param>
    internal void Show(string text, bool emphasis)
    {
        string shown = $" {text} ";
        if (shown == _text && emphasis == _emphasis) return;
        _text = shown;
        _emphasis = emphasis;
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        SetAttribute(_emphasis ? Emphasis : Plain);
        Move(0, 0);
        AddStr(TextWidth.Truncate(_text, Viewport.Width).PadRight(Viewport.Width));
        return true;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) return base.OnMouseEvent(mouse);
        Clicked?.Invoke();
        return true;
    }
}
