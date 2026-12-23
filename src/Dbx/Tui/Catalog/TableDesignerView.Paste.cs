using Dbx.Core.Catalog;
using Shared.Core;
using Shared.Tui.Grid;

namespace Dbx.Tui;

internal sealed partial class TableDesignerView
{
    private void Paste(string text)
    {
        if (Busy || !CommitCell())
            return;
        try
        {
            var values = DelimitedText.Parse(text, '\t');
            // One value fills the selected cells; a block goes to the top left one.
            var range = SelectedCells();
            Apply(DraftPaste.Apply(Draft, range.FirstRow, range.FirstColumn, values, range.LastRow, range.LastColumn));
            FocusCell(range.FirstRow, range.FirstColumn);
            if (values is not [[_]])
                range = new GridRange(range.FirstRow, range.FirstColumn, range.FirstRow + values.Count - 1, range.FirstColumn + values[0].Count - 1);
            if (range.RowCount > 1 || range.ColumnCount > 1)
            {
                Position.AnchorRow = range.LastRow;
                Position.AnchorColumn = range.LastColumn;
                _grid.Redraw();
            }
        }
        catch (FormatException ex)
        {
            Notice(ex.Message);
        }
    }
}
