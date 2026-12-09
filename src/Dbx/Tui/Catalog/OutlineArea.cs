using System.Text;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The outline of the Tables and views tab: the lines from the owner's first line, each cut from the owner's first column to the view's width
/// and filled with spaces to the right edge. The cursor's line takes the cursor's background while the outline has the focus. The keys and the
/// mouse go to the owner first (<see cref="TablesAndViewsView.OnOutlineKey"/>, <see cref="TablesAndViewsView.OnOutlineMouse"/>).
/// </summary>
internal sealed class OutlineArea : View
{
    private readonly TablesAndViewsView _owner;

    /// <summary>Creates the area of an owner. It takes the focus.</summary>
    /// <param name="owner">The view that owns the outline.</param>
    /// <exception cref="ArgumentNullException"><paramref name="owner"/> is <c>null</c>.</exception>
    public OutlineArea(TablesAndViewsView owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
        CanFocus = true;
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key) => _owner.OnOutlineKey(key) || base.OnKeyDown(key);

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse) => _owner.OnOutlineMouse(mouse) || base.OnMouseEvent(mouse);

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        IReadOnlyList<OutlineLine> lines = _owner.Lines();
        Attribute normal = GetAttributeForRole(VisualRole.Normal);

        // The cursor's background is shown only while the outline has the focus; without it the cursor's line is drawn as the others.
        Color band = CursorRow.For(normal, App?.Driver?.DefaultAttribute);
        int left = _owner.ClampedLeft();
        int top = _owner.FirstLine;
        int cursor = _owner.CursorLine;
        for (int y = 0; y < height; y++)
        {
            Move(0, y);
            int index = top + y;
            if (index >= lines.Count)
            {
                SetAttribute(normal);
                AddStr(new string(' ', width));
                continue;
            }

            bool onCursor = HasFocus && index == cursor;
            Attribute fill = onCursor ? new Attribute(normal.Foreground, band) : normal;
            int drawn = 0;
            int column = 0;

            // Each span is drawn as a run of its graphemes that fall in the visible columns. The visible graphemes of a line are contiguous, so the
            // runs follow each other on the row.
            foreach (OutlineSpan span in lines[index].Spans)
            {
                Attribute attribute = RoleAttribute(span.Role, normal);
                if (onCursor)
                {
                    attribute = RowStripe.Apply(attribute, normal.Background, band);
                }

                var run = new StringBuilder();
                foreach ((int offset, int length, int cells) in TextWidth.Graphemes(span.Text))
                {
                    if (column >= left && column + cells <= left + width)
                    {
                        run.Append(span.Text, offset, length);
                        drawn += cells;
                    }

                    column += cells;
                }

                if (run.Length > 0)
                {
                    SetAttribute(attribute);
                    AddStr(run.ToString());
                }
            }

            if (drawn < width)
            {
                SetAttribute(fill);
                AddStr(new string(' ', width - drawn));
            }
        }

        return true;
    }

    // The attribute of a span's role on the view's background: the dim grey for the secondary text, the kind symbol in the code colour, the
    // headers in bold, the errors in the status colour, and the names and values in the normal colours.
    private Attribute RoleAttribute(OutlineRole role, Attribute normal) => role switch
    {
        OutlineRole.Fold or OutlineRole.Dim or OutlineRole.Message or OutlineRole.Null => new Attribute(TablesAndViewsView.DimText, normal.Background),
        OutlineRole.KindSymbol => new Attribute(GetAttributeForRole(VisualRole.CodeType).Foreground, normal.Background),
        OutlineRole.Header => new Attribute(normal.Foreground, normal.Background, TextStyle.Bold),
        OutlineRole.Error => new Attribute(StatusColors.Error, normal.Background),
        _ => normal,
    };
}
