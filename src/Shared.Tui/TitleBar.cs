using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The title bar on the window's first row: the title on the left and the position on the right (for example the scroll position, or the
/// caret's line and column). The title has a clickable part (the file name, its marks and the down-arrow glyph) followed by the rest (for
/// example the mode). The row is drawn on the bar colours (<see cref="BarColors"/>), as the tab row is, not on the view's normal colours. It never
/// takes the focus.
/// </summary>
/// <remarks>
/// The title is cut at its right end to make room for the position, with a gap of two columns, so a narrow window shows the position and a
/// cut title; it is never wrapped. A left click on the clickable part (the columns it shows) raises <see cref="FileNameClicked"/>; a click on the
/// rest or the position does nothing.
/// </remarks>
public sealed class TitleBar : View
{
    private const int Gap = 2;

    private string _clickable = string.Empty;
    private string _rest = string.Empty;
    private string _position = string.Empty;

    /// <summary>Creates the bar. It shows nothing until its title and position are set.</summary>
    public TitleBar()
    {
        CanFocus = false;
    }

    /// <summary>Raised when the title is clicked with the left button (see the remarks on the class).</summary>
    public event EventHandler? FileNameClicked;

    /// <summary>Sets the title, on the left: its clickable part, then the rest of it.</summary>
    /// <param name="clickable">The clickable part: the file name, its marks and the glyph. A click on it raises <see cref="FileNameClicked"/>.</param>
    /// <param name="rest">The rest of the title, after the clickable part (for example the mode), which is not clickable.</param>
    public void SetTitle(string clickable, string rest)
    {
        ArgumentNullException.ThrowIfNull(clickable);
        ArgumentNullException.ThrowIfNull(rest);
        _clickable = clickable;
        _rest = rest;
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

    /// <summary>
    /// The screen bounds of the clickable part as the bar shows it (one row), for a menu that opens under the file name. At least one column wide,
    /// so that a menu has an anchor when no title is set yet.
    /// </summary>
    public System.Drawing.Rectangle ClickableBounds =>
        new(ViewportToScreen(new System.Drawing.Point(0, 0)), new System.Drawing.Size(Math.Max(1, ClickableColumns(Math.Max(0, Viewport.Width))), 1));

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Math.Max(0, Viewport.Width);
        if (width == 0)
        {
            return true;
        }

        int positionWidth = TextWidth.Columns(_position);
        string title = DisplayedTitle(width);
        int gap = width - TextWidth.Columns(title) - positionWidth;

        Move(0, 0);
        SetAttribute(new Attribute(BarColors.Text, BarColors.Background));
        AddStr(title + new string(' ', Math.Max(0, gap)) + _position);
        return true;
    }

    /// <summary>A left click on the title, in the first row, raises <see cref="FileNameClicked"/>. Other clicks are not taken.</summary>
    /// <param name="mouse">The mouse event. Its position is in the viewport's coordinates.</param>
    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        // The click only, not the release before it: the terminal sends both, and the dialog would open again when it closes.
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)
            && mouse.Position is { } position
            && position.Y == 0
            && position.X >= 0
            && position.X < ClickableColumns(Math.Max(0, Viewport.Width)))
        {
            FileNameClicked?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return base.OnMouseEvent(mouse);
    }

    // The title as the bar draws it in a row of the given width: cut at its right end to leave the position its room and the gap.
    private string DisplayedTitle(int width)
    {
        int positionWidth = TextWidth.Columns(_position);
        int titleWidth = _position.Length > 0 ? Math.Max(0, width - positionWidth - Gap) : width;
        return TextWidth.Truncate(_clickable + _rest, titleWidth);
    }

    // The columns of the clickable part as the bar shows it in a row of the given width: the whole part, or the part of it that the cut title keeps.
    private int ClickableColumns(int width) => Math.Min(TextWidth.Columns(_clickable), TextWidth.Columns(DisplayedTitle(width)));
}
