using System.Collections.Immutable;
using Mdedit.Core.Tables;
using Shared.Core;

namespace Scratchpad.Core.Canvas;

/// <summary>Commands on the cells, rows and columns of a grid.</summary>
public sealed partial class PadEditor
{
    /// <summary>The width of a new grid's columns.</summary>
    private const int NewColumnWidth = 10;

    /// <summary>Adds an empty column right or left of the cursor's, as wide as that one.</summary>
    public bool InsertColumn(bool left = false) => OnCell((grid, cursor) =>
    {
        if (grid.ColumnWidths.Length >= PadLimits.MaxColumns)
        {
            return false;
        }

        int at = left ? cursor.Column : cursor.Column + 1;
        GridBlock changed = grid with
        {
            ColumnWidths = grid.ColumnWidths.Insert(at, grid.ColumnWidths[cursor.Column]),
            Rows = [.. grid.Rows.Select(row => row.Insert(at, string.Empty))],
        };
        return Apply(Pad.With(changed), At(cursor, cursor.Row, at));
    });

    /// <summary>Removes the selected rows; one row stays.</summary>
    public bool RemoveRow() => OnCell((grid, cursor) =>
    {
        (int top, int bottom, _, _) = Selected(grid, cursor);
        int count = bottom - top + 1;
        if (count >= grid.Rows.Length)
        {
            return false;
        }

        GridBlock changed = grid with { Rows = grid.Rows.RemoveRange(top, count), HasHeader = grid.HasHeader && top > 0 };
        return Apply(Pad.With(changed), At(cursor, Math.Min(top, changed.Rows.Length - 1), cursor.Column));
    });

    /// <summary>Removes the selected columns; one column stays.</summary>
    public bool RemoveColumn() => OnCell((grid, cursor) =>
    {
        (_, _, int left, int right) = Selected(grid, cursor);
        int count = right - left + 1;
        if (count >= grid.ColumnWidths.Length)
        {
            return false;
        }

        GridBlock changed = grid with
        {
            ColumnWidths = grid.ColumnWidths.RemoveRange(left, count),
            Rows = [.. grid.Rows.Select(row => row.RemoveRange(left, count))],
        };
        return Apply(Pad.With(changed), At(cursor, cursor.Row, Math.Min(left, changed.ColumnWidths.Length - 1)));
    });

    /// <summary>Sets the width of the selected columns, or with null makes them as wide as their text.</summary>
    public bool SetColumnWidth(int? width) => OnCell((grid, cursor) =>
    {
        if (width is < 1 or > PadLimits.MaxSize)
        {
            return false;
        }

        (_, _, int left, int right) = Selected(grid, cursor);
        ImmutableArray<int?>.Builder widths = grid.ColumnWidths.ToBuilder();
        for (int column = left; column <= right; column++)
        {
            widths[column] = width;
        }

        return !widths.SequenceEqual(grid.ColumnWidths)
            && Apply(Pad.With(grid with { ColumnWidths = widths.ToImmutable() }), Cursor);
    });

    /// <summary>Makes the first row a header, or no header.</summary>
    public bool ToggleHeader() => OnCell((grid, _) => Apply(Pad.With(grid with { HasHeader = !grid.HasHeader }), Cursor));

    /// <summary>
    /// Ctrl+D: copies the selected rows of a grid, or the row of the cell that the cursor is on or in, and puts the copies below
    /// them. The cursor and the selection stay where they are. The header row is not copied: that is refused with a message.
    /// </summary>
    public bool DuplicateRows() => OnCell((grid, cursor) =>
    {
        (int top, int bottom, _, _) = Selected(grid, cursor);
        if (grid.HasHeader && top == 0)
        {
            LastEditError = TableEdit.HeaderCannotBeDuplicated;
            return false;
        }

        int count = bottom - top + 1;
        GridBlock changed = grid with { Rows = grid.Rows.InsertRange(bottom + 1, grid.Rows.Skip(top).Take(count)) };
        return Apply(Pad.With(changed), Cursor);
    });

    /// <summary>Empties the selected cells of a grid, or the cell that the cursor is on or in.</summary>
    public bool ClearCells() => OnCell((_, cursor) => ClearCells(cursor));

    /// <summary>Moves the selected rows of a grid, or the row of the cell that the cursor is on or in, down or up by one.</summary>
    public bool MoveRow(bool down) => OnCell((_, cursor) => MoveRows(cursor, down ? 1 : -1));

    /// <summary>Moves the selected columns of a grid, or the column of the cell that the cursor is on or in, right or left by one.</summary>
    public bool MoveColumn(bool right) => OnCell((_, cursor) => MoveColumns(cursor, right ? 1 : -1));

    /// <summary>Runs a command on the grid cell that the cursor is on or in.</summary>
    private bool OnCell(Func<GridBlock, GridCursor, bool> action)
    {
        GridCursor? cell = Owner(Cursor) as GridCursor;
        return cell is not null && Command(Run.None, () => action((GridBlock)Find(cell.Block)!, cell));
    }

    /// <summary>
    /// The item or the cell that a cursor inside its text is in, as the cursor on it: the commands that act on whole items and cells
    /// take it. Any other cursor is returned as it is.
    /// </summary>
    private static PadCursor Owner(PadCursor cursor) => cursor switch
    {
        TextCursor { Place.Kind: TextPlaceKind.Item } text => new ItemCursor(text.Block, text.Place.Row, text.Place.Row) { Entry = text.Entry },
        TextCursor { Place.Kind: TextPlaceKind.Cell } text =>
            new GridCursor(text.Block, text.Place.Row, text.Place.Column, text.Place.Row, text.Place.Column) { Entry = text.Entry },
        _ => cursor,
    };

    private static GridCursor At(GridCursor cursor, int row, int column) =>
        cursor with { Row = row, Column = column, EndRow = row, EndColumn = column, All = false, ShowsCurrent = false };

    private static (int Top, int Bottom, int Left, int Right) Selected(GridBlock grid, GridCursor cursor) => cursor.All
        ? (0, grid.Rows.Length - 1, 0, grid.ColumnWidths.Length - 1)
        : (Math.Min(cursor.Row, cursor.EndRow), Math.Max(cursor.Row, cursor.EndRow),
            Math.Min(cursor.Column, cursor.EndColumn), Math.Max(cursor.Column, cursor.EndColumn));

    private static ImmutableArray<T> Moved<T>(ImmutableArray<T> items, int first, int last, int step)
    {
        // The one that the block passes goes to its other side.
        T passed = items[step > 0 ? last + 1 : first - 1];
        return step > 0
            ? items.RemoveAt(last + 1).Insert(first, passed)
            : items.Insert(last + 1, passed).RemoveAt(first - 1);
    }

    private bool MoveRows(GridCursor cursor, int step)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        (int top, int bottom, _, _) = Selected(grid, cursor);

        // The header row does not move, and nothing moves above it.
        int fixedRows = grid.HasHeader ? 1 : 0;
        if (top < fixedRows || top + step < fixedRows || bottom + step >= grid.Rows.Length)
        {
            return false;
        }

        return Apply(Pad.With(grid with { Rows = Moved(grid.Rows, top, bottom, step) }),
            cursor with { Row = cursor.Row + step, EndRow = cursor.EndRow + step });
    }

    private bool MoveColumns(GridCursor cursor, int step)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        (_, _, int left, int right) = Selected(grid, cursor);
        if (left + step < 0 || right + step >= grid.ColumnWidths.Length)
        {
            return false;
        }

        GridBlock changed = grid with
        {
            ColumnWidths = Moved(grid.ColumnWidths, left, right, step),
            Rows = [.. grid.Rows.Select(row => Moved(row, left, right, step))],
        };
        return Apply(Pad.With(changed), cursor with { Column = cursor.Column + step, EndColumn = cursor.EndColumn + step });
    }

    private bool PasteCells(GridCursor cursor, string text)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        (int top, int bottom, int left, int right) = Selected(grid, cursor);
        IReadOnlyList<IReadOnlyList<string>> values = Values(text);
        if (values is [[var value]])
        {
            values = [.. Enumerable.Repeat<IReadOnlyList<string>>([.. Enumerable.Repeat(value, right - left + 1)], bottom - top + 1)];
            if ((long)value.Length * (right - left + 1) * (bottom - top + 1) > PadLimits.MaxBytes)
            {
                return false;
            }
        }

        // A cell takes at least a byte, so that a grid with more of them is too large before it is built.
        int height = Math.Max(grid.Rows.Length, top + values.Count);
        int width = Math.Max(grid.ColumnWidths.Length, left + values.Max(row => row.Count));
        if (width > PadLimits.MaxColumns || (height > grid.Rows.Length || width > grid.ColumnWidths.Length) && (long)height * width > PadLimits.MaxBytes)
        {
            return false;
        }

        ImmutableArray<string> added = [.. Enumerable.Repeat(string.Empty, width - grid.ColumnWidths.Length)];
        ImmutableArray<string> empty = [.. Enumerable.Repeat(string.Empty, width)];
        var rows = ImmutableArray.CreateBuilder<ImmutableArray<string>>(height);
        for (int row = 0; row < height; row++)
        {
            ImmutableArray<string> cells = row < grid.Rows.Length ? grid.Rows[row].AddRange(added) : empty;
            if (row >= top && row < top + values.Count)
            {
                IReadOnlyList<string> pasted = values[row - top];
                cells = [.. cells.Take(left), .. pasted, .. cells.Skip(left + pasted.Count)];
            }

            rows.Add(cells);
        }

        GridBlock changed = grid with
        {
            ColumnWidths = grid.ColumnWidths.AddRange(Enumerable.Repeat(grid.ColumnWidths[^1], added.Length)),
            Rows = rows.MoveToImmutable(),
        };
        return Apply(Pad.With(changed), At(cursor, top, left) with
        {
            EndRow = top + values.Count - 1,
            EndColumn = left + values.Max(row => row.Count) - 1,
            ShowsCurrent = true,
        });
    }

    // The values of a text with tabs and line breaks. Quotes that are not those of a spreadsheet are plain characters.
    private static IReadOnlyList<IReadOnlyList<string>> Values(string text)
    {
        try
        {
            return DelimitedText.Parse(text, '\t');
        }
        catch (FormatException)
        {
            string lines = text.EndsWith('\n') ? text[..^1] : text;
            return [.. lines.Split('\n').Select(line => line.Split('\t'))];
        }
    }

    private bool ReplaceCell(GridCursor cursor, string text)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        TextPlace place = TextPlace.Cell(cursor.Row, cursor.Column);
        int caret = text.Length;
        var inside = new TextCursor(grid.Id, place, caret, caret, null) { Entry = cursor.Entry };
        return Apply(Pad.With(WithText(grid, place, text)), inside);
    }

    private bool ClearCells(GridCursor cursor)
    {
        var grid = (GridBlock)Find(cursor.Block)!;
        (int top, int bottom, int left, int right) = Selected(grid, cursor);
        ImmutableArray<ImmutableArray<string>>.Builder rows = grid.Rows.ToBuilder();
        bool cleared = false;
        for (int row = top; row <= bottom; row++)
        {
            ImmutableArray<string>.Builder cells = rows[row].ToBuilder();
            for (int column = left; column <= right; column++)
            {
                cleared |= cells[column].Length > 0;
                cells[column] = string.Empty;
            }

            rows[row] = cells.ToImmutable();
        }

        return cleared && Apply(Pad.With(grid with { Rows = rows.ToImmutable() }), cursor);
    }

    /// <summary>A new row below a row, with the cursor on it in the same column.</summary>
    private bool InsertRow(GridBlock grid, int at, int column, PadPoint entry)
    {
        ImmutableArray<string> row = [.. Enumerable.Repeat(string.Empty, grid.ColumnWidths.Length)];
        var cursor = new GridCursor(grid.Id, at, column, at, column) { Entry = entry };
        return Apply(Pad.With(grid with { Rows = grid.Rows.Insert(at, row) }), cursor);
    }
}
