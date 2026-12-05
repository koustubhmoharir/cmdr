using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The divider row between the editor and the results: the result tabs and Messages, the selected one highlighted, and the status at the right
/// end (see <see cref="ResultsBar"/>). A left click on a tab's text raises <see cref="TabSelected"/> with the tab's index. The row cannot take
/// the focus.
/// </summary>
internal sealed class ResultsDivider : View
{
    private static readonly Attribute Normal = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute Selected = new(BarColors.Background, BarColors.Text, TextStyle.Bold);

    private IReadOnlyList<string> _labels = [];
    private int _selected = -1;
    private string _status = string.Empty;

    /// <summary>Creates the divider, showing <c> Results </c> until it is given tabs.</summary>
    public ResultsDivider()
    {
        CanFocus = false;
    }

    /// <summary>Raised when a left click lands on a tab, with the index of the tab.</summary>
    public event Action<int>? TabSelected;

    /// <summary>Shows the tabs and the status, replacing the ones shown.</summary>
    /// <param name="labels">The tab labels in order; empty before the first run.</param>
    /// <param name="selected">The index of the selected tab, or -1.</param>
    /// <param name="status">The status text, or an empty string.</param>
    public void Show(IReadOnlyList<string> labels, int selected, string status)
    {
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(status);
        _labels = labels;
        _selected = selected;
        _status = status;
        SetNeedsDraw();
    }

    /// <summary>The layout of the row at a width, as it is drawn. Used by the drawing and the clicks.</summary>
    /// <param name="width">The width in columns.</param>
    internal ResultsBarRow LayoutAt(int width) => ResultsBar.Layout(_labels, _selected, _status, width);

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        Move(0, 0);
        foreach (ResultsBarPart part in LayoutAt(Viewport.Width).Parts)
        {
            SetAttribute(part.Selected ? Selected : Normal);
            AddStr(part.Text);
        }

        return true;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } position)
        {
            return base.OnMouseEvent(mouse);
        }

        int tab = LayoutAt(Viewport.Width).TabAt(position.X);
        if (tab >= 0)
        {
            TabSelected?.Invoke(tab);
        }

        return true;
    }
}
