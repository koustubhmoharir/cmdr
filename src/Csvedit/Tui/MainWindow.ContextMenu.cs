using Shared.Tui;
using Shared.Tui.Grid;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    // Keep the target separate from the cursor while the modal menu dispatches its command.
    private sealed record MenuTarget(int? Row, int Column, System.Drawing.Rectangle Bounds);
    private MenuTarget? _menuTarget;

    private bool OutsideSelectedRange => _menuTarget is { Row: int row } target
        && _grid.SelectedRange is { } range && !range.Contains(row, target.Column);

    private GridRange? MenuCellRange()
    {
        if (_menuTarget is not { } target) return null;
        int row = target.Row ?? _model.Position.Row;
        return new GridRange(row, target.Column, row, target.Column);
    }

    private void RowCommandCell(out int row, out int column)
    {
        if (_menuTarget is { Row: int clicked } target)
            (row, column) = (clicked, target.Column);
        else
            CursorCell(out row, out column);
    }

    private void ShowContextCommands(int? row, int column)
    {
        if (_field is not null || _grid.VisibleCellBounds(row ?? -1, column) is not { } bounds) return;
        var cells = new List<PaletteCommand>();
        if (row is int r)
        {
            if (CellRevertCommand(r, column) is { } revert) cells.Add(revert);
            if (!_readOnly || _model.Map[column].IsFormula)
                cells.Add(new("Edit cell", () =>
                {
                    _model.Position.ClearRange();
                    _model.Position.Row = r;
                    _model.Position.Column = column;
                    _model.Selection.ClearOtherArea(column, _model.Layout.AreaBoundary);
                    EditCell(r, column, multiline: false);
                }));
            cells.Add(new("Copy", () => CopySelection(false, new GridRange(r, column, r, column))));
            cells.Add(new("Show value", () => ShowValue(r, column)));
        }

        var columns = CsveditHints.ColumnCommands(_model.Position.PinnedSeparatorX.HasValue).ToList();
        if (CanShowRevert(column, out int fileColumn) && _document.CanRevertColumn(fileColumn))
            columns.Add(new("Revert column", () => ApplyRevert(o => o.RevertColumn(fileColumn))));

        _menuTarget = new(row, column, bounds);
        try
        {
            CommandPalette.ShowContext(Ui, bounds, cells, columns, row.HasValue && !_readOnly ? CsveditHints.RowCommands : []);
        }
        finally
        {
            _menuTarget = null;
        }
        RefreshBars();
    }
}
