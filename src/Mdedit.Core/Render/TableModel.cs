using System.Collections.Immutable;

namespace Mdedit.Core.Render;

/// <summary>
/// The structure of a pipe table: the alignment of each column and its rows, in source order. The cells are the content of a
/// table block; the layout draws the grid from them.
/// </summary>
/// <param name="Alignments">The alignment of each column. Its length is the number of columns.</param>
/// <param name="Rows">The header row, then the body rows, in source order.</param>
public sealed record TableModel(ImmutableArray<ColumnAlignment> Alignments, ImmutableArray<TableRowModel> Rows)
{
    /// <summary>Absolute source ranges of editable AsciiDoc cells; null entries have no safe inline source.</summary>
    public ImmutableArray<ImmutableArray<TableSourceCell?>> SourceCells { get; init; }
}

/// <summary>A source range for an ordinary AsciiDoc table cell.</summary>
public sealed record TableSourceCell(int Start, int End);
