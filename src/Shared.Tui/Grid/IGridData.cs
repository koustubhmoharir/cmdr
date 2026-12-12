using Terminal.Gui.Drawing;

namespace Shared.Tui.Grid;

/// <summary>
/// How a cell is drawn. <see cref="Normal"/> is the plain text. <see cref="Dim"/> is a cell with no value (dbx: NULL; csvedit: a cell its row does not
/// have), drawn in a dim grey and never matched by a search. <see cref="Edited"/> is a cell changed and not yet saved (csvedit): its background is
/// the amber of <see cref="DataGrid.EditedBackground"/>, the SheetKraft "edited cells yellow", darkened so that its black text reads on the dark and
/// the light themes. <see cref="Marked"/> is a cell whose text is cut from a longer value (csvedit's truncated values): the text is drawn normally in
/// the blue of <see cref="DataGrid.MarkedText"/>, so that it reads as a note on the value rather than a change to it.
/// </summary>
public enum GridCellStyle
{
    /// <summary>The plain text of the cell.</summary>
    Normal,

    /// <summary>A cell with no value: dim grey, and never matched by a search.</summary>
    Dim,

    /// <summary>A cell changed and not yet saved: drawn on the edited background.</summary>
    Edited,

    /// <summary>A truncated value or computation error drawn in the marked colour.</summary>
    Marked,

    /// <summary>A computed result drawn in the formula colour.</summary>
    Computed,
}

/// <summary>The cells a DataGrid shows. Row and column indexes are zero-based.</summary>
public interface IGridData
{
    /// <summary>The number of columns.</summary>
    int ColumnCount { get; }

    /// <summary>The number of rows.</summary>
    int RowCount { get; }

    /// <summary>Whether the gutter has a mark column, after the row number (see <see cref="GutterMark"/>). Its width is one column more when true.</summary>
    bool HasGutterMarks { get; }

    /// <summary>The first column of an optional second area, or null for a single area.</summary>
    int? AreaBoundary => null;

    /// <summary>Whether column names occupy a second header row.</summary>
    bool ShowHeaderNames => false;

    /// <summary>An optional foreground for a cell on its actual background.</summary>
    Color? CellForeground(int row, int column, Color background) => null;

    /// <summary>The name of a column, unfitted.</summary>
    /// <param name="column">The column, zero-based.</param>
    string Header(int column);

    /// <summary>Optional parts of a split-colored header: its letter, name, right-aligned type and optional trailing mark.</summary>
    /// <param name="column">The column, zero-based.</param>
    (string Letter, string Name, string Type, string Mark)? HeaderParts(int column) => null;

    /// <summary>The text of a cell in the grid, before it is fitted to its column (one line).</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    string CellText(int row, int column);

    /// <summary>The full text of a cell, for the value viewer and copy.</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    string FullText(int row, int column);

    /// <summary>How a cell is drawn (see <see cref="GridCellStyle"/>).</summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    GridCellStyle Style(int row, int column);

    /// <summary>
    /// The mark of a row in the gutter, drawn in one column after the row number (csvedit: <c>⚠</c> for a malformed row, <c>+</c> for an inserted
    /// one); null for none. Asked only when <see cref="HasGutterMarks"/> is true.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    string? GutterMark(int row);

    /// <summary>Whether a column is right-aligned (dbx: numeric).</summary>
    /// <param name="column">The column, zero-based.</param>
    bool IsRightAligned(int column);

    /// <summary>
    /// The index in <see cref="CellText(int, int)"/> from which the rest of the cell's text is drawn dim (a note after the value, such as dbx's
    /// tab number); -1 for none. The text before the index keeps the cell's own style, and the grid maps the index onto the fitted text, so that
    /// an ellipsis cut inside the dim part is dim too and a cut before it leaves no dim text.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    int DimFrom(int row, int column) => -1;
}
