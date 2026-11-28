using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tui;

/// <summary>
/// The title bar on the window's first row: the title on the left (the file name, with its marks) and the position on the right (the scroll
/// position in view mode, the caret's line and column in edit mode). The row is drawn on the bar colours (<see cref="BarColors"/>), as the
/// key hints are. It never takes the focus.
/// </summary>
/// <remarks>
/// The title is cut at its right end to make room for the position, with a gap of two columns, so a narrow window shows the position and a
/// cut title; it is never wrapped.
/// </remarks>
internal sealed class TitleBar : View
{
    private const int Gap = 2;

    private string _title = string.Empty;
    private string _position = string.Empty;

    /// <summary>Creates the bar. It shows nothing until its title and position are set.</summary>
    public TitleBar()
    {
        CanFocus = false;
    }

    /// <summary>Sets the title, on the left.</summary>
    /// <param name="title">The title.</param>
    public void SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        _title = title;
        SetNeedsDraw();
    }

    /// <summary>Sets the position, at the right edge.</summary>
    /// <param name="position">The position.</param>
    public void SetPosition(string position)
    {
        ArgumentNullException.ThrowIfNull(position);
        _position = position;
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Math.Max(0, Viewport.Width);
        if (width == 0)
        {
            return true;
        }

        int positionWidth = TextWidth.Columns(_position);
        int titleWidth = _position.Length > 0 ? Math.Max(0, width - positionWidth - Gap) : width;
        string title = TextWidth.Truncate(_title, titleWidth);
        int gap = width - TextWidth.Columns(title) - positionWidth;

        Move(0, 0);
        SetAttribute(new Attribute(BarColors.Text, BarColors.Background));
        AddStr(title + new string(' ', Math.Max(0, gap)) + _position);
        return true;
    }
}
