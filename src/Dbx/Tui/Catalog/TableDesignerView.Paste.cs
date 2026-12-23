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
            var result = DraftPaste.Apply(Draft, Position.Row, Position.Column, values,
                Position.AnchorRow ?? -1, Position.AnchorColumn ?? -1);
            Apply(result);
            FocusCell(Position.Row, Position.Column);
        }
        catch (FormatException ex)
        {
            Notice(ex.Message);
        }
    }
}
