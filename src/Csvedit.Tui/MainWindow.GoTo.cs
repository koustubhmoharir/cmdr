using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// Go to (Ctrl+G): the go-to dialog with the cursor's row in its field; the cell it names becomes the cursor, and the selection is dropped. The
/// dialog reads the text with <see cref="CsvGoTo.Parse"/>, against the rows and columns read so far.
/// </summary>
internal sealed partial class MainWindow
{
    /// <summary>Ctrl+G: the go-to dialog.</summary>
    internal static readonly Key GoToKey = Key.G.WithCtrl;

    /// <summary>Ctrl+G: shows the go-to dialog. Returns false for a key it does not bind.</summary>
    private bool HandleGoToKey(Key key)
    {
        if (key != GoToKey)
        {
            return false;
        }

        ShowGoTo();
        return true;
    }

    // The label gives the rows that exist now, and says when the file is still being read.
    private void ShowGoTo()
    {
        GridLayout layout = _model.Layout;
        string reading = _document.Index.Complete ? string.Empty : ", reading";
        string label = $"Row (1–{layout.RowCount:N0}{reading}):";
        long current = layout.RowCount == 0 ? 1 : _model.Position.Row + 1L;

        // The dialog is in this window's tab: the cursor moves when it answers, and the answer comes after it has closed.
        GoToDialog.Ask(Ui, this, current, label, text =>
            CsvGoTo.Parse(text, _model.Data.RowCount, _model.Data.ColumnCount, _model.Data.ColumnRawName, _document.Index.Complete), target =>
            {
                if (_disposed || target is not { } chosen)
                {
                    return;
                }

                _model.Position.ClearRange();
                _model.Position.Row = chosen.Row;
                if (chosen.ViewColumn is { } column)
                {
                    _model.Position.Column = column;
                    _model.Selection.ClearOtherArea(column, _model.Layout.AreaBoundary);
                }

                _grid.Redraw();
                RefreshBars();
            });
    }
}
