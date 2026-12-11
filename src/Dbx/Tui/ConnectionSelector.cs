using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The selected connection's name at the start of the top row, as a button for the connections: <c>sk-dev* ▾ ┃</c>. The name is cut with an
/// ellipsis when it is long (see <see cref="TabBarLayout.MaxTitleWidth"/>), and a <c>*</c> after it marks a connection with a modified query
/// tab. The row is drawn on the bar colours in bold, and the separator <c>┃</c> at its end in the normal weight. With no connection the view is
/// empty and takes no columns.
/// </summary>
/// <remarks>
/// A left click (a click, not a press or a release) on any column but the separator raises <see cref="Clicked"/>; the window shows the menu of
/// the connections there. The view cannot take the focus.
/// </remarks>
internal sealed class ConnectionSelector : View
{
    private const string Separator = "┃";

    private static readonly Attribute Normal = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute Bold = new(BarColors.Text, BarColors.Background, TextStyle.Bold);

    private string? _title;
    private bool _modified;

    /// <summary>Creates the selector, empty. Its width follows its text, so it takes no columns until <see cref="Show"/> gives it a connection.</summary>
    public ConnectionSelector()
    {
        CanFocus = false;
        Height = 1;
        Width = Dim.Func(_ => TextWidth.Columns(Label));
    }

    /// <summary>Raised when a left click lands on the selector, but not on its separator.</summary>
    public event Action? Clicked;

    /// <summary>
    /// The text drawn: the connection's name, the <c>*</c> of a modified connection, the drop-down mark and the separator. Empty without a
    /// connection. The view draws it itself; <see cref="View.Text"/> is not used.
    /// </summary>
    internal string Label => _title is null ? string.Empty : Body + Separator;

    /// <summary>Shows the selected connection, or none.</summary>
    /// <param name="title">The title of the connection, or null when no connection is selected.</param>
    /// <param name="modified">Whether a query tab of the connection is modified.</param>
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
