using Shared.Tui.Grid;

namespace Shared.Tui.Tests.Grid;

/// <summary>The model of a test grid over fake data: its layout, a cursor position and an empty column selection.</summary>
internal sealed class FakeGridModel(IGridData data) : IGridModel
{
    public GridLayout Layout { get; } = new(data);

    public GridPosition Position { get; } = new();

    public GridColumnSelection Selection { get; } = new(data.ColumnCount);
}
