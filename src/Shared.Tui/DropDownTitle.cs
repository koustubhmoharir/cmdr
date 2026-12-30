using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// A title at the start of the top row that opens a menu, as a button: <c>sk-dev* ▾ ┃</c>. The title is cut with an ellipsis when it is long (see
/// <see cref="TabBarLayout.MaxTitleWidth"/>), and a <c>*</c> after it marks a modified item. The row is drawn on the bar colours in bold, and the
/// separator <c>┃</c> at its end in the normal weight. With no title the view is empty and takes no columns.
/// </summary>
/// <remarks>
/// A left click (a click, not a press or a release) on any column but the separator raises <see cref="Clicked"/>; the window shows the menu there.
/// The view cannot take the focus. dbx shows the selected connection in it, and termex and smgr their menus.
/// </remarks>
public sealed class DropDownTitle : View
{
    private const string Separator = "┃";

    private static readonly Attribute Normal = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute Bold = new(BarColors.Text, BarColors.Background, TextStyle.Bold);

    private string? _title;
    private bool _modified;

    /// <summary>Creates the view, empty. Its width follows its text, so it takes no columns until <see cref="Show"/> gives it a title.</summary>
    public DropDownTitle()
    {
        CanFocus = false;
        Height = 1;
        Width = Dim.Func(_ => TextWidth.Columns(Label));
    }

    /// <summary>Raised when a left click lands on the view, but not on its separator.</summary>
    public event Action? Clicked;

    /// <summary>
    /// The text drawn: the title, the <c>*</c> of a modified item, the drop-down mark and the separator. Empty without a title. The view draws it
    /// itself; <see cref="View.Text"/> is not used.
    /// </summary>
    public string Label => _title is null ? string.Empty : Body + Separator;

    /// <summary>Shows the title, or none.</summary>
    /// <param name="title">The title, or null for none.</param>
    /// <param name="modified">Whether the title's item is modified.</param>
    public void Show(string? title, bool modified)
    {
        _title = title;
        _modified = modified;
        SetNeedsLayout();
        SetNeedsDraw();
    }

    // The text before the separator: a space, the title cut to the bar's title width, the modified mark, and the drop-down mark between spaces.
    private string Body =>
        " " + TextWidth.Truncate(_title!, TabBarLayout.MaxTitleWidth) + (_modified ? "*" : string.Empty) + " ▾ ";

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        if (_title is null)
        {
            return true;
        }

        Move(0, 0);
        SetAttribute(Bold);
        AddStr(Body);
        SetAttribute(Normal);
        AddStr(Separator);
        return true;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } position)
        {
            return base.OnMouseEvent(mouse);
        }

        // The separator is the last column of the text; a click there does nothing.
        int columns = TextWidth.Columns(Label);
        if (columns > 0 && position.X >= 0 && position.X < columns - 1)
        {
            Clicked?.Invoke();
        }

        return true;
    }
}
