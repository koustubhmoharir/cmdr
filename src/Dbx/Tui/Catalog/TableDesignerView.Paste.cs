using Dbx.Core.Catalog;
using Shared.Core;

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
            // One value fills the selected cells; a block goes to the current cell.
            bool fill = values.Count == 1 && values[0].Count == 1;
            var result = fill && _grid.SelectedRange is { } range
                ? DraftPaste.Apply(Draft, range.FirstRow, range.FirstColumn, values, range.LastRow, range.LastColumn)
                : DraftPaste.Apply(Draft, Position.Row, Position.Column, values);
            Apply(result);
            FocusCell(Position.Row, Position.Column);
        }
        catch (FormatException ex)
        {
            Notice(ex.Message);
        }
    }
}
