using System.Collections.Immutable;
using Mdedit.Core.Render;

namespace Scratchpad.Core.Canvas;

/// <summary>A block as it is drawn: its rectangle and its rows of cells, made when they are asked for.</summary>
public sealed class PadBlockView
{
    private const string Bullets = "•◦▪";

    private static readonly CellStyle Plain = new(StyleRole.Body);
    private static readonly CellStyle Line = new(StyleRole.TableBorder);

    private readonly BlockBody _body;
    private readonly PadCursor? _cursor;
    private readonly int _scrollX;
    private readonly int _scrollY;
    private readonly PadMarks _marks;

    internal PadBlockView(BlockBody body, PadCursor? cursor, int scrollX, int scrollY, PadMarks marks)
    {
        _body = body;
        _cursor = cursor;
        _scrollX = scrollX;
        _scrollY = scrollY;
        _marks = marks;
    }

    /// <summary>The <see cref="PadBlock.Id"/>.</summary>
    public int Id => _body.Block.Id;

    /// <summary>The block on the canvas, its border included.</summary>
    public PadRect Rect => _body.Rect;

    /// <summary>The number of content rows above the shown ones.</summary>
    public int HiddenAbove => _scrollY;

    /// <summary>The number of content rows below the shown ones.</summary>
    public int HiddenBelow => Math.Max(0, _body.Height - _scrollY - (Rect.Height - 2));

    /// <summary>
    /// The cells beside the block that lengthen the notches of the left and right side; empty unless the cursor is on the block.
    /// They are not part of the block: only the drawing knows them.
    /// </summary>
    public ImmutableArray<PadTick> Ticks => _cursor is OnBlockCursor on
        ? [Tick(Rect.X - 1, on.Cell.Y, "╺"), Tick(Rect.Right + 1, on.Cell.Y, "╸")]
        : [];

    private bool IsGrid => _body.Block is GridBlock;

    // The current cell, and the cells of the selection, which has at least that one.
    private GridArea? CurrentCell => _cursor switch
    {
        GridCursor on => new(on.Row, on.Column, on.Row, on.Column),
        TextCursor { Place: { Kind: TextPlaceKind.Cell } place } => new(place.Row, place.Column, place.Row, place.Column),
        _ => null,
    };

    private GridArea? SelectedCells => _cursor is GridCursor on
        ? on.All ? new(0, 0, _body.RowTops.Length - 1, _body.ColumnWidths.Length - 1) : new(Math.Min(on.Row, on.EndRow), Math.Min(on.Column, on.EndColumn), Math.Max(on.Row, on.EndRow), Math.Max(on.Column, on.EndColumn))
        : CurrentCell;

    /// <summary>The cells of one row, from 0 to the height minus 1. Their widths add up to the width of the block.</summary>
    public ImmutableArray<PadCell> Row(int row)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, Rect.Height);

        int inner = Rect.Width - 2;
        var columns = new PadCell?[inner];
        var cells = ImmutableArray.CreateBuilder<PadCell>(Rect.Width);
        if (row == 0 || row == Rect.Height - 1)
        {
            bool top = row == 0;
            for (int column = 0; column < inner; column++)
            {
                bool junction = IsJunction(column + _scrollX);
                // Next to the selected cells, also where the border cuts them.
                int beside = top ? _scrollY : _scrollY + Rect.Height - 3;
                bool heavy = !junction && IsWithin(SelectedCells, column + _scrollX, beside);
                bool current = heavy && IsWithin(CurrentCell, column + _scrollX, beside);
                string line = heavy ? "━" : junction ? top ? "┬" : "┴" : "─";
                columns[column] = current
                    ? Strong(line)
                    : heavy ? Outline(line)
                    : Border(line, top ? PadEdges.Top : PadEdges.Bottom);
            }

            if (top)
            {
                TopText(columns);
            }
            else
            {
                BottomText(columns);
            }

            if (_cursor is OnBlockCursor over)
            {
                Notch(columns, over.Cell.X - Rect.X - 1, top);
            }

            PadEdges side = top ? PadEdges.Top : PadEdges.Bottom;
            cells.Add(Border(top ? "╭" : "╰", side | PadEdges.Left));
            Add(cells, columns);
            cells.Add(Border(top ? "╮" : "╯", side | PadEdges.Right));
            return cells.ToImmutable();
        }

        Array.Fill(columns, new PadCell(" ", 1, Plain, PadCellKind.Content, PadCellFlags.None));
        bool rule = Content(columns, row - 1 + _scrollY);
        bool notched = _cursor is OnBlockCursor on && on.Cell.Y == Rect.Y + row;
        cells.Add(notched ? Strong(rule ? "┽" : "┥") : Side(_scrollX, rule ? "├" : "│", PadEdges.Left));
        Add(cells, columns);
        cells.Add(notched ? Strong(rule ? "┾" : "┝") : Side(_scrollX + inner - 1, rule ? "┤" : "│", PadEdges.Right));
        return cells.ToImmutable();

        PadCell Side(int column, string text, PadEdges side) =>
            IsWithin(CurrentCell, column, row - 1 + _scrollY) ? Strong("┃")
                : !rule && IsWithin(SelectedCells, column, row - 1 + _scrollY) ? Outline("┃")
                : Border(text, side);
    }

    private static void Add(ImmutableArray<PadCell>.Builder cells, PadCell?[] columns)
    {
        // A column without a cell is the second of a wide one.
        foreach (PadCell? cell in columns)
        {
            if (cell is { } present)
            {
                cells.Add(present);
            }
        }
    }

    private PadCell Border(string text, PadEdges side)
    {
        PadCellKind kind = _cursor switch
        {
            EdgeCursor edge => (Rect.EdgesAt(edge.Cell) & side) != 0 ? PadCellKind.CursorLine : PadCellKind.Border,
            null => PadCellKind.Border,
            _ => PadCellKind.CursorBorder,
        };
        return new PadCell(text, 1, Line, kind, PadCellFlags.None);
    }

    // A line between the cells of a grid, at a column and row of the content: thick around the current cell, and around the
    // rest of the selection in a colour of its own, always without the junctions. It is on no side of the block, so it has the colour of the cursor when all four sides have it.
    private PadCell InnerLine(string text, int column, int row)
    {
        bool current = IsOutline(CurrentCell, column, row);
        if (text is not ("─" or "│") || (!current && !IsOutline(SelectedCells, column, row)))
        {
            return Border(text, PadEdges.None);
        }

        string heavy = text == "─" ? "━" : "┃";
        return current ? Strong(heavy) : Outline(heavy);
    }

    // A line at the place of the cursor itself.
    private static PadCell Strong(string text) => new(text, 1, Line, PadCellKind.CursorLine, PadCellFlags.None);

    // A line around the selected cells, away from the current one.
    private static PadCell Outline(string text) => new(text, 1, Line, PadCellKind.SelectionLine, PadCellFlags.None);

    // Whether a column and row of the content are on the outline of some cells. The junctions at its corners are not: their arms
    // reach into the lines of other cells.
    private bool IsOutline(GridArea? cells, int column, int row) =>
        (IsWithinColumns(cells, column) && (IsWithinRows(cells, row + 1) != IsWithinRows(cells, row - 1)) && !IsWithinRows(cells, row))
        || (IsWithinRows(cells, row) && (IsWithinColumns(cells, column + 1) != IsWithinColumns(cells, column - 1)) && !IsWithinColumns(cells, column));

    private bool IsWithin(GridArea? cells, int column, int row) => IsWithinColumns(cells, column) && IsWithinRows(cells, row);

    private bool IsWithinColumns(GridArea? cells, int column) =>
        cells is { } area && column >= _body.ColumnLefts[area.Left] && column < RightOf(area.Right);

    private bool IsWithinRows(GridArea? cells, int row) => cells is { } area
        && row >= _body.RowTops[area.Top] && row < _body.RowTops[area.Bottom] + _body.RowHeights[area.Bottom];

    // The column after a grid column. The last one is padded to the width of the block.
    private int RightOf(int column) =>
        column == _body.ColumnWidths.Length - 1 ? int.MaxValue : _body.ColumnLefts[column] + _body.ColumnWidths[column];

    private static PadTick Tick(int x, int y, string text) =>
        new(new PadPoint(x, y), Strong(text));

    // The notch of the top or bottom border, at the column that an arrow key would move to. Its tick points out of the block.
    // A character of the caption or of the overflow mark stays and is marked instead.
    private void Notch(PadCell?[] columns, int column, bool top)
    {
        // The second column of a wide character has no cell of its own.
        int at = column;
        while (columns[at] is null)
        {
            at--;
        }

        PadCell cell = columns[at]!.Value;
        bool junction = IsJunction(column + _scrollX);
        columns[at] = cell.Kind is PadCellKind.Caption or PadCellKind.Marker
            ? cell with { Flags = cell.Flags | PadCellFlags.Notch }
            : Strong(top ? junction ? "╀" : "┸" : junction ? "╁" : "┰");
    }

    private bool IsJunction(int column) =>
        IsGrid && column > 0 && column < _body.Width && Array.BinarySearch(_body.ColumnLefts, column + 1) >= 0;

    private void TopText(PadCell?[] columns)
    {
        int inner = columns.Length;
        string? marker = HiddenAbove > 0 ? Overflow("▴", HiddenAbove, inner) : null;
        int reserved = marker is null ? 0 : marker.Length + 2;
        int at = 0;
        if (_body.Block.Caption is { } caption && inner - reserved >= 3)
        {
            // Each part keeps the offset of its first character in the caption, for the marks of a search.
            var parts = new List<(string Text, int Width, int Start)>();
            int offset = 0;
            foreach (string grapheme in Graphemes.Of(caption))
            {
                (string shown, int width) = TextRows.Shown(grapheme);
                parts.Add((shown, width, offset));
                offset += grapheme.Length;
            }

            int room = inner - reserved - 2;
            if (parts.Sum(part => part.Width) > room)
            {
                int used = 0;
                int count = 0;
                while (count < parts.Count && used + parts[count].Width <= room - 1)
                {
                    used += parts[count++].Width;
                }

                parts.RemoveRange(count, parts.Count - count);
                parts.Add(("…", 1, -1));
            }

            columns[at++] = Border(" ", PadEdges.Top);
            IReadOnlyList<PadMark> marks = _marks.Of(Id, TextPlace.Whole, caption: true);
            foreach ((string text, int width, int start) in parts)
            {
                columns[at] = new PadCell(text, width, Plain, PadCellKind.Caption, PadMarks.FlagsAt(marks, start));
                for (int column = 1; column < width; column++)
                {
                    columns[at + column] = null;
                }

                at += width;
            }

            columns[at++] = Border(" ", PadEdges.Top);
        }

        if (marker is not null)
        {
            Mark(columns, at, marker, PadEdges.Top);
        }
    }

    private void BottomText(PadCell?[] columns)
    {
        if (HiddenBelow > 0)
        {
            Mark(columns, 0, Overflow("▾", HiddenBelow, columns.Length), PadEdges.Bottom);
        }
    }

    private static string Overflow(string arrow, int rows, int room)
    {
        string full = $"{arrow} {rows} more";
        string shorter = $"{arrow} {rows}";
        return full.Length + 2 <= room ? full : shorter.Length <= room ? shorter : arrow;
    }

    private void Mark(PadCell?[] columns, int at, string marker, PadEdges side)
    {
        // Blanks around the mark where there is room for them.
        if (at == 0 && marker.Length + 1 <= columns.Length)
        {
            columns[at++] = Border(" ", side);
        }

        foreach (char c in marker)
        {
            if (at >= columns.Length)
            {
                return;
            }

            columns[at++] = new PadCell(c.ToString(), 1, Plain, PadCellKind.Marker, PadCellFlags.None);
        }

        if (at < columns.Length)
        {
            columns[at] = Border(" ", side);
        }
    }

    /// <summary>Draws a row of the content into the columns; returns whether it is a line between grid rows.</summary>
    private bool Content(PadCell?[] columns, int row)
    {
        if (row >= _body.Height)
        {
            return false;
        }

        switch (_body.Block)
        {
            case TextBlock:
                Text(columns, row, 0, _body.Text!, TextPlace.Whole, PadCellFlags.None);
                return false;

            case ListBlock list:
                int index = _body.ItemAt(row);
                BodyUnit unit = _body.Items[index];
                if (row == unit.Top)
                {
                    string bullet = Bullets[list.Items[index].Level % Bullets.Length].ToString();
                    Glyph(columns, unit.Left - 2, new Glyph(bullet, 1, new CellStyle(StyleRole.ListMarker), -1), PadCellKind.Marker, BulletFlags(index));
                }

                Text(columns, row - unit.Top, unit.Left, unit.Rows, TextPlace.Item(index), PadCellFlags.None);
                return false;

            default:
                return GridContent(columns, row);
        }
    }

    private bool GridContent(PadCell?[] columns, int row)
    {
        var grid = (GridBlock)_body.Block;
        if (grid.Rows.Length == 0)
        {
            return false;
        }

        int index = Array.BinarySearch(_body.RowTops, row);
        index = index >= 0 ? index : ~index - 1;
        int line = row - _body.RowTops[index];
        bool rule = line >= _body.RowHeights[index];
        if (rule)
        {
            for (int column = 0; column < columns.Length; column++)
            {
                columns[column] = InnerLine(IsJunction(column + _scrollX) ? "┼" : "─", column + _scrollX, row);
            }

            return true;
        }

        for (int column = 0; column < _body.ColumnWidths.Length; column++)
        {
            int left = _body.ColumnLefts[column] - _scrollX;
            if (left > columns.Length)
            {
                break;
            }

            bool last = column == _body.ColumnWidths.Length - 1;
            int right = last ? columns.Length : left + _body.ColumnWidths[column];
            if (right < 0)
            {
                continue;
            }

            if (column > 0 && left - 1 >= 0 && left - 1 < columns.Length)
            {
                columns[left - 1] = InnerLine("│", left - 1 + _scrollX, row);
            }

            PadCellFlags flags = index == 0 && grid.HasHeader ? PadCellFlags.Header : PadCellFlags.None;
            for (int at = Math.Max(0, left); at < Math.Min(columns.Length, right); at++)
            {
                columns[at] = columns[at]!.Value with { Flags = flags };
            }

            TextRows rows = _body.Cells[(index * _body.ColumnWidths.Length) + column];
            Text(columns, line, _body.ColumnLefts[column], rows, TextPlace.Cell(index, column), flags, _body.ColumnLefts[column] + _body.ColumnWidths[column]);
        }

        return false;
    }

    // The bullet alone marks the current item and the items of a selection.
    private PadCellFlags BulletFlags(int item)
    {
        if (_cursor is not ItemCursor on)
        {
            return PadCellFlags.None;
        }

        PadCellFlags flags = item == on.Item ? PadCellFlags.Current : PadCellFlags.None;
        bool selected = on.Item != on.Anchor && item >= Math.Min(on.Item, on.Anchor) && item <= Math.Max(on.Item, on.Anchor);
        return selected ? flags | PadCellFlags.Selected : flags;
    }

    /// <summary>Draws one row of a text at a column of the content.</summary>
    private void Text(PadCell?[] columns, int row, int left, TextRows rows, TextPlace place, PadCellFlags flags, int end = int.MaxValue)
    {
        if (row >= rows.Count)
        {
            return;
        }

        var inside = _cursor is TextCursor cursor && cursor.Place == place ? cursor : null;
        bool source = inside?.Source == true;
        TextRow line = rows.Rows[row];
        if (line.IsRule && line.Glyphs.Length > 0)
        {
            for (int column = left; column - _scrollX < columns.Length; column++)
            {
                Glyph(columns, column, line.Glyphs[0], PadCellKind.Content, flags);
            }

            return;
        }

        IReadOnlyList<PadMark> matches = _marks.Of(Id, place, caption: false);
        int at = left;
        foreach (Glyph glyph in line.Glyphs)
        {
            if (at - _scrollX >= columns.Length || at >= end)
            {
                break;
            }

            PadCellFlags marks = flags | PadMarks.FlagsAt(matches, glyph.Offset);
            if (inside is not null
                && glyph.Offset >= Math.Min(inside.Offset, inside.Anchor) && glyph.Offset < Math.Max(inside.Offset, inside.Anchor))
            {
                marks |= PadCellFlags.Selected;
            }

            // A character that does not fit its grid column is not shown.
            Glyph shown = at + glyph.Width > end ? glyph with { Text = " ", Width = end - at } : glyph;
            bool active = inside?.ActiveSpan is { } span && glyph.Offset >= span.Start && glyph.Offset < span.End;
            Glyph(columns, at, shown, source ? PadCellKind.Source : PadCellKind.Content, marks, active);
            at += glyph.Width;
        }
    }

    /// <summary>Puts a glyph at a column of the content. A wide character that the block cuts is shown as blanks.</summary>
    private void Glyph(PadCell?[] columns, int column, Glyph glyph, PadCellKind kind, PadCellFlags flags, bool active = false)
    {
        int from = column - _scrollX;
        int to = from + glyph.Width;
        if (from < 0 || to > columns.Length || glyph.Text == " ")
        {
            for (int at = Math.Max(0, from); at < Math.Min(columns.Length, to); at++)
            {
                columns[at] = new PadCell(" ", 1, glyph.Style, kind, flags, glyph.Color, active, glyph.Link);
            }

            return;
        }

        columns[from] = new PadCell(glyph.Text, glyph.Width, glyph.Style, kind, flags, glyph.Color, active, glyph.Link);
        for (int at = from + 1; at < to; at++)
        {
            columns[at] = null;
        }
    }

    /// <summary>The first and last row and column of some cells of a grid.</summary>
    private readonly record struct GridArea(int Top, int Left, int Bottom, int Right);
}
