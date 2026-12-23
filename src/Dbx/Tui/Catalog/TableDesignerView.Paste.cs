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
            // One value fills the selected cells; a block goes to the top left one.
            var range = SelectedCells();
            Apply(DraftPaste.Apply(Draft, range.FirstRow, range.FirstColumn, values, range.LastRow, range.LastColumn));
            FocusCell(range.FirstRow, range.FirstColumn);
        }
        catch (FormatException ex)
        {
            Notice(ex.Message);
        }
    }
}
