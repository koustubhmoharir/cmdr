using Mdedit.Core.Render;

namespace Mdedit.Core.Asciidoc;

/// <summary>A parsed table: its columns and its rows, with the pieces of source that each cell shows.</summary>
/// <param name="Columns">The alignment and style of each column.</param>
/// <param name="Rows">The rows in source order.</param>
internal sealed record TableData(List<TableColumn> Columns, List<TableRowData> Rows)
{
    /// <summary>
    /// The style letter that a cell is shown with: its own, else in a body row its column's. A header cell is not read as
    /// AsciiDoc.
    /// </summary>
    public char StyleOf(TableCellData cell, bool isHeader)
    {
        char style = cell.Style != '\0' || isHeader || cell.Column >= Columns.Count ? cell.Style : Columns[cell.Column].Style;
        return isHeader && style == 'a' ? '\0' : style;
    }
}

/// <summary>A column: its alignment and the style of its body cells (a letter such as <c>e</c>, or <c>'\0'</c>).</summary>
internal readonly record struct TableColumn(ColumnAlignment Alignment, char Style);

/// <summary>A row of a table.</summary>
internal sealed class TableRowData
{
    public bool IsHeader { get; set; }

    /// <summary>Where the row's source starts.</summary>
    public required int Start { get; init; }

    /// <summary>The cells that the source writes, each in its column; a column with no cell here is covered or missing.</summary>
    public required List<TableCellData> Cells { get; init; }
}

/// <summary>A cell.</summary>
/// <param name="Column">The column the cell starts in.</param>
/// <param name="Pieces">Its content without the surrounding white space; pieces of one source line have the same line break.</param>
/// <param name="Style">The style letter of its specifier, or <c>'\0'</c>.</param>
/// <param name="Position">Where the cell's content ends in the source: the next delimiter or the end of the line.</param>
internal readonly record struct TableCellData(int Column, List<Line> Pieces, char Style, int Position)
{
    /// <summary>Whether it is a further copy of a repeated cell: it shows the source of the first, which alone maps it.</summary>
    public bool IsCopy { get; init; }

    /// <summary>The content of an AsciiDoc cell as blocks, or null for a cell of inline text.</summary>
    public List<Node>? Blocks { get; init; }
}
