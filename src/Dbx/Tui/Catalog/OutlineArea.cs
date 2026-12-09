using System.Text;
using Shared.Core;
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

            // The matches of the open search in this line's text, with the current match's line in the active colours. A match is drawn in the
            // match colours even on the cursor's line, since the current match is often there.
            IReadOnlyList<SearchMatch> hits = _owner.MatchesOf(index);
            bool current = index == _owner.CurrentMatchLine;
            int drawn = 0;
            int column = 0;
            int offset = 0;
            int hit = 0;

            // Each span is drawn as runs of its graphemes that fall in the visible columns, a run for each stretch with one attribute. The visible
            // graphemes of a line are contiguous, so the runs follow each other on the row.
            foreach (OutlineSpan span in lines[index].Spans)
            {
                Attribute attribute = RoleAttribute(span.Role, normal);
                var run = new StringBuilder();
                Attribute? runAttribute = null;
                foreach ((int graphemeOffset, int length, int cells) in TextWidth.Graphemes(span.Text))
                {
                    // The matches are in order and do not overlap, so the first one not yet passed is the only one that can hold this grapheme.
                    int at = offset + graphemeOffset;
                    while (hit < hits.Count && hits[hit].End <= at)
                    {
                        hit++;
                    }

                    bool matched = hit < hits.Count && hits[hit].Start < at + length;
                    if (column >= left && column + cells <= left + width)
                    {
                        Attribute cell = matched
                            ? current ? SearchColors.Active(attribute) : SearchColors.Match(attribute)
                            : onCursor ? RowStripe.Apply(attribute, normal.Background, band) : attribute;
                        if (runAttribute is { } previous && !previous.Equals(cell))
                        {
                            DrawRun(run, previous);
                        }

                        runAttribute = cell;
                        run.Append(span.Text, graphemeOffset, length);
                        drawn += cells;
                    }

                    column += cells;
                }

                if (runAttribute is { } last)
                {
                    DrawRun(run, last);
                }

                offset += span.Text.Length;
            }

            if (drawn < width)
            {
                SetAttribute(fill);
                AddStr(new string(' ', width - drawn));
            }
        }

        return true;
    }

    // Draws the text of a run in its attribute and empties the run. A run with no text draws nothing.
    private void DrawRun(StringBuilder run, Attribute attribute)
    {
        if (run.Length == 0)
        {
            return;
        }

        SetAttribute(attribute);
        AddStr(run.ToString());
        run.Clear();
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
