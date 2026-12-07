namespace Shared.Tui.Grid;

/// <summary>What a DataGrid shows: the layout of the cells, the cursor and scroll position, and the column selection.</summary>
public interface IGridModel
{
    /// <summary>The layout of the grid, over its data.</summary>
    GridLayout Layout { get; }

    /// <summary>The cursor and scroll of the grid. It is kept while the grid is shown again.</summary>
    GridPosition Position { get; }

    /// <summary>The selected columns of the grid.</summary>
    GridColumnSelection Selection { get; }
}
