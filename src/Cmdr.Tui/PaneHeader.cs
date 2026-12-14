using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cmdr.Tui;

/// <summary>
/// The one-row title line above a pane: <c>── Title ────</c>, the rule filling the rest of the row. The panes have no boxes, so this line
/// is what names them. Drawn with plain cells, and it redraws only when its title or its focus state changes. The title is drawn in the
/// focus role while its pane has the focus. A left press on the line focuses the pane (<paramref name="onClick"/>).
/// </summary>
/// <remarks>
/// <paramref name="junction"/> gives the column, in the coordinates of the line's superview, where a divider comes down to the line from
/// below: the line draws <c>┴</c> there. It is read at each draw, from the frames, and null (or a column outside the line) draws none.
/// </remarks>
internal sealed class PaneHeader : View
{
    private const char Rule = '─';
    private const string Lead = "── ";
    private const string Trail = " ";
    private const string JunctionFromAbove = "┴";

    private readonly Action _onClick;
    private readonly Func<int?>? _junction;
    private string _title = string.Empty;
    private bool _paneFocused;

    /// <summary>Creates the line. <paramref name="onClick"/> runs on a left press, to focus the pane.</summary>
    public PaneHeader(Action onClick, Func<int?>? junction = null)
    {
        _onClick = onClick;
        _junction = junction;
        CanFocus = false;
    }

    /// <summary>The title text, drawn after the lead rule. Redraws only when it changes.</summary>
    public string HeaderTitle
    {
        get => _title;
        set
        {
            if (value == _title)
            {
                return;
            }

            _title = value;
            SetNeedsDraw();
        }
    }

    /// <summary>Whether the pane has the focus; the title is drawn in the focus role while it does. Redraws only when it changes.</summary>
    public bool PaneFocused
    {
        get => _paneFocused;
        set
        {
            if (value == _paneFocused)
            {
                return;
            }

            _paneFocused = value;
            SetNeedsDraw();
        }
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        if (width <= 0)
        {
            return true;
        }

        Attribute rule = GetAttributeForRole(VisualRole.Normal);
        Attribute title = GetAttributeForRole(_paneFocused ? VisualRole.Focus : VisualRole.Normal);

        // The title is cut to what the lead and trail leave; below that, only the lead rule fits.
        int room = width - Lead.Length - Trail.Length;
        string shown = room > 0 ? TextWidth.Truncate(_title, room) : string.Empty;
        int used = room > 0 ? Lead.Length + TextWidth.Columns(shown) + Trail.Length : 0;
        int rest = Math.Max(0, width - used);

        Move(0, 0);
        SetAttribute(rule);
        AddStr(room > 0 ? Lead : TextWidth.Truncate(Lead, width));
        if (room > 0)
        {
            SetAttribute(title);
            AddStr(shown);
            SetAttribute(rule);
            AddStr(Trail + new string(Rule, rest));
        }

        int? junction = _junction?.Invoke() - Frame.X;
        if (junction is { } column && column >= 0 && column < width)
        {
            Move(column, 0);
            SetAttribute(rule);
            AddStr(JunctionFromAbove);
        }

        return true;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed))
        {
            return base.OnMouseEvent(mouse);
        }

        _onClick();
        return true;
    }
}
