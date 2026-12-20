using Shared.Tui;
using Terminal.Gui.Input;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView
{
    private void ShowCellMenu(int row, int column)
    {
        if (Busy || !CommitCell() || _grid.VisibleCellBounds(row, column) is not { } bounds) return;
        if (_grid.SelectedRange is not { } range || !range.Contains(row, column))
            FocusCell(row, column);
        else
            _grid.SetFocus();

        bool existing = row < Draft.Columns.Count;
        var cells = new List<PaletteCommand>
        {
            new("Edit cell", () => { FocusCell(row, column); OpenCell(null); }),
        };
        if (column == 1)
            cells.Add(new("Type suggestions", () => { FocusCell(row, column); ShowChoices(); }));
        if (existing && (column == 2 || column == 3))
            cells.Add(new(column == 2 ? "Toggle null" : "Toggle key", () =>
            {
                if (Position.Column != column)
                {
                    var selected = SelectedCells();
                    FocusCell(row, column);
                    Position.Row = selected.FirstRow;
                    Position.AnchorRow = selected.LastRow;
                    Position.AnchorColumn = column;
                }
                GridKey(Key.Space);
            }));
        if (existing)
        {
            cells.Add(new("Copy", () => GridKey(Key.C.WithCtrl)));
            cells.Add(new("Cut", () => GridKey(Key.X.WithCtrl)));
        }
        cells.Add(new("Paste", () =>
        {
            if (_context.App.Clipboard is { } clipboard && clipboard.TryGetClipboardData(out string text)) Paste(text);
            else Notice("Clipboard unavailable; use terminal paste.");
        }));
        if (existing) cells.Add(new("Clear", () => GridKey(Key.Delete)));

        var rows = new List<PaletteCommand> { new("Insert row above", () => InsertRow(true)) };
        if (existing)
        {
            rows.Add(new("Insert row below", () => InsertRow(false)));
            rows.Add(new("Remove rows", RemoveRows));
            if (row > 0) rows.Add(new("Move row up", () => { FocusCell(row, column); MoveRow(-1); }));
            if (row + 1 < Draft.Columns.Count) rows.Add(new("Move row down", () => { FocusCell(row, column); MoveRow(1); }));
        }
        CommandPalette.ShowContext(_context.App, bounds, cells, rows);
    }
}
