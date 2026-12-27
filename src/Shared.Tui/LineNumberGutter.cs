using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui;

/// <summary>
/// The line-number gutter of a view: the 1-based source line of each row of the view, drawn in a dim colour at the left of the view. It has the
/// width of the document's line count's digits plus one space, and it is hidden, with no width, when line numbers are off.
/// </summary>
/// <remarks>
/// <para>
/// <b>What it shows.</b> A row shows the source line only when it starts that line's display: its nearest row above that has a line (as the
/// owner maps the rows) shows another source line, or there is no such row within <see cref="MaxRowsAbove"/>. A continuation row of a
/// wrapped line, a block's later row and a row without a line are blank. A folded section's heading row shows the heading's line, since its first
/// mapped cell is the heading's text.
/// </para>
/// <para>
/// <b>Source of the rows.</b> The gutter does not read the view or the buffer: its owner gives it the function that maps a row to its source line, or
/// null. It never takes the focus. A mouse event goes to the owner's handler when it has one, and is otherwise taken with no effect.
/// </para>
/// <para>
/// <b>The caret's row.</b> When the owner gives a function for the caret's row, that row gets the <see cref="CurrentLineMark"/> in the gap after the
/// numbers, the last column, which is blank in every row. The function is read at each draw, so the owner redraws the gutter when the caret moves.
/// </para>
/// </remarks>
public sealed class LineNumberGutter : View
{
    /// <summary>
    /// How many rows above a row are searched for the nearest row with a line. A run of rows without one longer than this is taken as the
    /// start of the document's display, so the row is numbered.
    /// </summary>
    internal const int MaxRowsAbove = 64;

    // The gap after the number, between the digits and the content.
    private const int Gap = 1;

    private readonly Func<int, int?> _sourceLineOfRow;
    private readonly Func<Attribute, Attribute> _dimOf;
    private readonly Func<Mouse, bool>? _mouse;
    private readonly Func<int?>? _cursorRow;

    // The digits of the largest number the gutter shows: the digits of the document's line count, at least one.
    private int _digits = 1;

    /// <summary>Creates a hidden gutter over a row-to-source-line mapping.</summary>
    /// <param name="sourceLineOfRow">
    /// The 1-based source line of a row of the view, or null for a row that shows no source text. Negative rows are above the viewport.
    /// </param>
    /// <param name="dimOf">The attribute of the numbers, from the view's normal attribute, so that the numbers keep the look of the application.</param>
    /// <param name="mouse">
    /// Handles a mouse event on the gutter, and returns true when it is handled. Null takes every mouse event with no effect, so that the view
    /// under the gutter is not clicked.
    /// </param>
    /// <param name="cursorRow">
    /// The row of the view that holds the caret, which gets the <see cref="CurrentLineMark"/>, or null when no row is marked. Read at each draw.
    /// A row outside the viewport marks nothing.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument that is required is <c>null</c>.</exception>
    public LineNumberGutter(Func<int, int?> sourceLineOfRow, Func<Attribute, Attribute> dimOf, Func<Mouse, bool>? mouse = null, Func<int?>? cursorRow = null)
    {
        ArgumentNullException.ThrowIfNull(sourceLineOfRow);
        ArgumentNullException.ThrowIfNull(dimOf);
        _sourceLineOfRow = sourceLineOfRow;
        _dimOf = dimOf;
        _mouse = mouse;
        _cursorRow = cursorRow;
        CanFocus = false;
        Visible = false;
        Width = 0;
    }

    /// <summary>The width of the gutter for a document of a number of lines: the digits of the line count, and the gap.</summary>
    /// <param name="lineCount">The number of lines of the document.</param>
    public static int WidthFor(int lineCount) => Math.Max(1, lineCount).ToString().Length + Gap;

    /// <summary>Shows the gutter, with the width for a document of a number of lines.</summary>
    /// <param name="lineCount">The number of lines of the document; a change of it widens or narrows the gutter.</param>
    public void Show(int lineCount)
    {
        // The owner calls this for every change of the text, so a change that keeps the digits does nothing (no layout of the view).
        int digits = WidthFor(lineCount) - Gap;
        if (Visible && digits == _digits)
        {
            return;
        }

        _digits = digits;
        Width = WidthFor(lineCount);
        Visible = true;
        SetNeedsDraw();
    }

    /// <summary>Hides the gutter and gives it no width, so that the view takes the column.</summary>
    public void Hide()
    {
        if (!Visible)
        {
            return;
        }

        Visible = false;
        Width = 0;
    }

    /// <summary>Redraws the gutter, after the view's rows changed.</summary>
    public void Refresh() => SetNeedsDraw();

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        if (width <= 0 || height <= 0)
        {
            return true;
        }

        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        Attribute dim = _dimOf(normal);
        int? cursor = _cursorRow?.Invoke();
        for (int y = 0; y < height; y++)
        {
            Move(0, y);
            SetAttribute(normal);
            AddStr(new string(' ', width));
            if (NumberText(y) is { } text)
            {
                Move(0, y);
                SetAttribute(dim);
                AddStr(text);
            }

            // The gap after the numbers is the last column, so the mark never covers a number.
            if (y == cursor)
            {
                Move(width - 1, y);
                SetAttribute(CurrentLineMark.Of(normal));
                AddStr(CurrentLineMark.Glyph.ToString());
            }
        }

        return true;
    }

    /// <summary>The text of a row's number, right-aligned in the digits and followed by the gap, or null when the row shows none.</summary>
    /// <param name="row">The row within the viewport.</param>
    private string? NumberText(int row)
    {
        if (_sourceLineOfRow(row) is not { } line || !StartsSourceLine(row, line))
        {
            return null;
        }

        return line.ToString().PadLeft(_digits) + new string(' ', Gap);
    }

    /// <summary>
    /// Whether a row starts the display of a source line: the nearest row above it with a line shows another line, or none is found
    /// within <see cref="MaxRowsAbove"/> rows.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <param name="line">The source line the row shows.</param>
    private bool StartsSourceLine(int row, int line)
    {
        for (int above = row - 1; above >= row - MaxRowsAbove; above--)
        {
            if (_sourceLineOfRow(above) is { } previous)
            {
                return previous != line;
            }
        }

        return true;
    }

    /// <summary>The mouse event goes to the owner's handler; without one the event is taken with no effect.</summary>
    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse) => _mouse?.Invoke(mouse) ?? true;
}
