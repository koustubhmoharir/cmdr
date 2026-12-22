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

    internal PadBlockView(BlockBody body, PadCursor? cursor, int scrollX, int scrollY)
    {
        _body = body;
        _cursor = cursor;
        _scrollX = scrollX;
        _scrollY = scrollY;
    }

    /// <summary>The <see cref="PadBlock.Id"/>.</summary>
    public int Id => _body.Block.Id;

    /// <summary>The block on the canvas, its border included.</summary>
    public PadRect Rect => _body.Rect;

    /// <summary>The number of content rows above the shown ones.</summary>
    public int HiddenAbove => _scrollY;

    /// <summary>The number of content rows below the shown ones.</summary>
    public int HiddenBelow => Math.Max(0, _body.Height - _scrollY - (Rect.Height - 2));

    private bool IsGrid => _body.Block is GridBlock;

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
                columns[column] = Border(junction ? top ? "┬" : "┴" : "─", top ? PadEdges.Top : PadEdges.Bottom);
            }

            if (top)
            {
                TopText(columns);
            }
            else
            {
                BottomText(columns);
            }

            PadEdges side = top ? PadEdges.Top : PadEdges.Bottom;
            cells.Add(Border(top ? "╭" : "╰", side | PadEdges.Left));
            Add(cells, columns);
            cells.Add(Border(top ? "╮" : "╯", side | PadEdges.Right));
            return cells.ToImmutable();
        }

        Array.Fill(columns, new PadCell(" ", 1, Plain, PadCellKind.Content, PadCellFlags.None));
        bool rule = Content(columns, row - 1 + _scrollY);
        cells.Add(Border(rule ? "├" : "│", PadEdges.Left));
        Add(cells, columns);
        cells.Add(Border(rule ? "┤" : "│", PadEdges.Right));
        return cells.ToImmutable();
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
        bool shows = _cursor switch
        {
            EdgeCursor edge => (Rect.EdgesAt(edge.Cell) & side) != 0,
            null => false,
            _ => true,
        };
        return new PadCell(text, 1, Line, shows ? PadCellKind.CursorBorder : PadCellKind.Border, PadCellFlags.None);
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
            List<(string Text, int Width)> parts = [.. Graphemes.Of(caption).Select(TextRows.Shown)];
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
                parts.Add(("…", 1));
            }

            columns[at++] = Border(" ", PadEdges.Top);
            foreach ((string text, int width) in parts)
            {
                columns[at] = new PadCell(text, width, Plain, PadCellKind.Caption, PadCellFlags.None);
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
                PadCellFlags flags = ItemFlags(index);
                if (flags != PadCellFlags.None)
                {
                    for (int column = Math.Max(0, unit.Left - 2 - _scrollX); column < columns.Length; column++)
                    {
                        columns[column] = columns[column]!.Value with { Flags = flags };
                    }
                }

                if (row == unit.Top)
                {
                    string bullet = Bullets[list.Items[index].Level % Bullets.Length].ToString();
                    Glyph(columns, unit.Left - 2, new Glyph(bullet, 1, new CellStyle(StyleRole.ListMarker), -1), PadCellKind.Marker, flags);
                }

                Text(columns, row - unit.Top, unit.Left, unit.Rows, TextPlace.Item(index), flags);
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
                columns[column] = Border(IsJunction(column + _scrollX) ? "┼" : "─", PadEdges.None);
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
                columns[left - 1] = Border("│", PadEdges.None);
            }

            PadCellFlags flags = GridFlags(index, column) | (index == 0 && grid.HasHeader ? PadCellFlags.Header : PadCellFlags.None);
            for (int at = Math.Max(0, left); at < Math.Min(columns.Length, right); at++)
            {
                columns[at] = columns[at]!.Value with { Flags = flags };
            }

            TextRows rows = _body.Cells[(index * _body.ColumnWidths.Length) + column];
            Text(columns, line, _body.ColumnLefts[column], rows, TextPlace.Cell(index, column), flags, _body.ColumnLefts[column] + _body.ColumnWidths[column]);
        }

        return false;
    }

    private PadCellFlags ItemFlags(int item)
    {
        switch (_cursor)
        {
            case ItemCursor on:
                PadCellFlags flags = item == on.Item ? PadCellFlags.Current : PadCellFlags.None;
                bool selected = on.Item != on.Anchor && item >= Math.Min(on.Item, on.Anchor) && item <= Math.Max(on.Item, on.Anchor);
                return selected ? flags | PadCellFlags.Selected : flags;
            case TextCursor inside:
                return inside.Place.Row == item ? PadCellFlags.Current : PadCellFlags.None;
            default:
                return PadCellFlags.None;
        }
    }

    private PadCellFlags GridFlags(int row, int column)
    {
        switch (_cursor)
        {
            case GridCursor on:
                PadCellFlags flags = row == on.Row && column == on.Column ? PadCellFlags.Current : PadCellFlags.None;
                bool selected = (on.Row != on.AnchorRow || on.Column != on.AnchorColumn)
                    && row >= Math.Min(on.Row, on.AnchorRow) && row <= Math.Max(on.Row, on.AnchorRow)
                    && column >= Math.Min(on.Column, on.AnchorColumn) && column <= Math.Max(on.Column, on.AnchorColumn);
                return selected ? flags | PadCellFlags.Selected : flags;
            case TextCursor inside:
                return inside.Place.Row == row && inside.Place.Column == column ? PadCellFlags.Current : PadCellFlags.None;
            default:
                return PadCellFlags.None;
        }
    }

    /// <summary>Draws one row of a text at a column of the content.</summary>
    private void Text(PadCell?[] columns, int row, int left, TextRows rows, TextPlace place, PadCellFlags flags, int end = int.MaxValue)
    {
        if (row >= rows.Count)
        {
            return;
        }

        bool source = _body.Inside == place;
        var inside = _cursor as TextCursor;
        TextRow line = rows.Rows[row];
        if (line.IsRule && line.Glyphs.Length > 0)
        {
            for (int column = left; column - _scrollX < columns.Length; column++)
            {
                Glyph(columns, column, line.Glyphs[0], PadCellKind.Content, flags);
            }

            return;
        }

        int at = left;
        foreach (Glyph glyph in line.Glyphs)
        {
            if (at - _scrollX >= columns.Length || at >= end)
            {
                break;
            }

            PadCellFlags marks = flags;
            if (source && inside is not null
                && glyph.Offset >= Math.Min(inside.Offset, inside.Anchor) && glyph.Offset < Math.Max(inside.Offset, inside.Anchor))
            {
                marks |= PadCellFlags.Selected;
            }

            // A character that does not fit its grid column is not shown.
            Glyph shown = at + glyph.Width > end ? glyph with { Text = " ", Width = end - at } : glyph;
            Glyph(columns, at, shown, source ? PadCellKind.Source : PadCellKind.Content, marks);
            at += glyph.Width;
        }
    }

    /// <summary>Puts a glyph at a column of the content. A wide character that the block cuts is shown as blanks.</summary>
    private void Glyph(PadCell?[] columns, int column, Glyph glyph, PadCellKind kind, PadCellFlags flags)
    {
        int from = column - _scrollX;
        int to = from + glyph.Width;
        if (from < 0 || to > columns.Length || glyph.Text == " ")
        {
            for (int at = Math.Max(0, from); at < Math.Min(columns.Length, to); at++)
            {
                columns[at] = new PadCell(" ", 1, glyph.Style, kind, flags);
            }

            return;
        }

        columns[from] = new PadCell(glyph.Text, glyph.Width, glyph.Style, kind, flags);
        for (int at = from + 1; at < to; at++)
        {
            columns[at] = null;
        }
    }
}
