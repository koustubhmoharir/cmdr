using Csvedit.Core.Document;
using Shared.Tui;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    private bool CanShowRevert(int viewColumn, out int fileColumn)
    {
        fileColumn = -1;
        if (_readOnly || _field is not null || BusyMessage() is not null
            || _model.Map.FileColumn(viewColumn) is not int mapped)
        {
            return false;
        }

        fileColumn = mapped;
        return true;
    }

    private PaletteCommand? CellRevertCommand(int row, int column)
    {
        if (!CanShowRevert(column, out int fileColumn)) return null;

        string? original;
        try
        {
            if (!_document.TryGetOriginalCell(row, fileColumn, out original)) return null;
        }
        catch (FileChangedException)
        {
            ShowMessage(FileChanged, error: true);
            return null;
        }

        string value = original is null ? "(missing)" : original.Length == 0 ? "(empty)" : TextWidth.Truncate(CsvGridData.Display(original), 40);
        return new PaletteCommand($"Revert to {value}", () => ApplyRevert(o => o.RevertCell(row, fileColumn)));
    }

    private void ApplyRevert(Action<Overlay> operation)
    {
        if (TryEdit(operation, out _) is { } error)
        {
            ShowMessage(error, error: true);
            return;
        }

        DocumentChanged();
    }
}
