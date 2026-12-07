using Dbx.Core.Execution;
using Shared.Tui.Grid;

namespace Dbx.Tui;

/// <summary>
/// The cells of a result set as the grid shows them: the values formatted by <see cref="ValueText"/>, NULL drawn as <c>NULL</c> and dimmed, and
/// the numeric columns right-aligned. Pure.
/// </summary>
internal sealed class ResultGridData : IGridData
{
    /// <summary>The text of NULL in the grid.</summary>
    public const string NullText = "NULL";

    private readonly IReadOnlyList<ResultColumn> _columns;
    private readonly IReadOnlyList<object?[]> _rows;

    private ResultGridData(IReadOnlyList<ResultColumn> columns, IReadOnlyList<object?[]> rows)
    {
        _columns = columns;
        _rows = rows;
    }

    /// <inheritdoc/>
    public int ColumnCount => _columns.Count;

    /// <inheritdoc/>
    public int RowCount => _rows.Count;

    /// <inheritdoc/>
    public string Header(int column) => _columns[column].Name;

    /// <inheritdoc/>
    public string CellText(int row, int column) => ValueText.Format(_rows[row][column]) ?? NullText;

    /// <inheritdoc/>
    public string FullText(int row, int column) => ValueText.Full(_rows[row][column]) ?? NullText;

    /// <inheritdoc/>
    public GridCellStyle Style(int row, int column) => _rows[row][column] is null or DBNull ? GridCellStyle.Dim : GridCellStyle.Normal;

    /// <inheritdoc/>
    public bool HasGutterMarks => false;

    /// <inheritdoc/>
    public string? GutterMark(int row) => null;

    /// <inheritdoc/>
    public bool IsRightAligned(int column) => IsNumeric(_columns[column].FieldType);

    /// <summary>Lays out the grid of a result set's rows delivered so far.</summary>
    /// <param name="columns">The columns, in order.</param>
    /// <param name="rows">The rows delivered so far; each has one value per column.</param>
    public static GridLayout Layout(IReadOnlyList<ResultColumn> columns, IReadOnlyList<object?[]> rows) =>
        new(new ResultGridData(columns, rows));

    /// <summary>Whether a column type is numeric, and so right-aligned.</summary>
    /// <param name="type">The .NET type of the column.</param>
    public static bool IsNumeric(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        Type actual = Nullable.GetUnderlyingType(type) ?? type;
        return actual == typeof(byte) || actual == typeof(sbyte) || actual == typeof(short) || actual == typeof(ushort)
            || actual == typeof(int) || actual == typeof(uint) || actual == typeof(long) || actual == typeof(ulong)
            || actual == typeof(float) || actual == typeof(double) || actual == typeof(decimal);
    }
}
