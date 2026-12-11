using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// The copy keys and the value viewer of the window: Ctrl+C copies the selection (or the cursor's cell) as tab-separated text, Alt+C as CSV in the
/// file's delimiter and quoting, Ctrl+A selects every cell, Ctrl+Enter shows the cursor cell's whole value, and Ctrl+Up and Ctrl+Down scroll one row
/// keeping the cursor.
/// </summary>
/// <remarks>
/// The text goes to the terminal's clipboard as OSC 52 when it fits in one sequence, and to the application's clipboard always (so that it is the
/// same text there), as mdedit's copy does. A selection over <see cref="CsvCopy.MaxBytes"/> is not copied.
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>Ctrl+C: copies the selection as tab-separated text.</summary>
    internal static readonly Key CopyKey = Key.C.WithCtrl;

    /// <summary>Alt+C: copies the selection as CSV.</summary>
    internal static readonly Key CopyCsvKey = Key.C.WithAlt;

    /// <summary>Ctrl+A: selects every cell.</summary>
    internal static readonly Key SelectAllKey = Key.A.WithCtrl;

    /// <summary>Ctrl+Enter: shows the cursor cell's whole value.</summary>
    internal static readonly Key ValueKey = Key.Enter.WithCtrl;

    /// <summary>Ctrl+Up: scrolls the rows up one row, keeping the cursor.</summary>
    internal static readonly Key ScrollUpKey = Key.CursorUp.WithCtrl;

    /// <summary>Ctrl+Down: scrolls the rows down one row, keeping the cursor.</summary>
    internal static readonly Key ScrollDownKey = Key.CursorDown.WithCtrl;

    /// <summary>The message of a copy over <see cref="CsvCopy.MaxBytes"/>.</summary>
    internal const string TooLargeToCopyCells = "The selection is too large to copy (over 64 MB).";

    /// <summary>The message when a copy's captured data or definitions are superseded.</summary>
    private const string CopyDataChanged = "Copy cancelled: the data changed";

    private FormulaCopy? _formulaCopy;

    /// <summary>Captures the cells, their view and the versions a waiting copy depends on.</summary>
    private sealed record FormulaCopy(GridRange Range, CsvGridData Data, bool AsCsv, long Version, long FormulaRevision);

    /// <summary>The copy, value and scroll keys. Returns false for a key they do not bind.</summary>
    private bool HandleCopyKey(Key key)
    {
        if (key == CopyKey)
        {
            CopySelection(asCsv: false);
            return true;
        }

        if (key == CopyCsvKey)
        {
            CopySelection(asCsv: true);
            return true;
        }

        if (key == SelectAllKey)
        {
            _grid.SelectAll();
            RefreshBars();
            return true;
        }

        if (key == ValueKey)
        {
            ShowValue();
            return true;
        }

        if (key == ScrollUpKey || key == ScrollDownKey)
        {
            _grid.ScrollRows(key == ScrollDownKey ? 1 : -1, keepCursor: true);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Copies the selection (or the cursor's cell) as text, and says how many cells it was. The rows are read through the document's rows, on the UI
    /// thread; a selection over the limit is not copied, and the message says so.
    /// </summary>
    /// <param name="asCsv">True for CSV in the file's delimiter and quoting, false for tab-separated text.</param>
    /// <returns>True when the text was copied; false when there is nothing to copy or the selection is too large (a message says so).</returns>
    private bool CopySelection(bool asCsv)
    {
        if (_model.Layout.RowCount == 0)
        {
            return false;
        }

        GridRange range = _grid.SelectedRange ?? CursorRange();
        CsvGridData data = _model.Data;
        _formulaCopy = null;
        if (Enumerable.Range(range.FirstColumn, range.ColumnCount).Any(column => _model.Map[column].IsFormula))
        {
            if (_formulaEngine.State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex)
            {
                _formulaCopy = new FormulaCopy(range, data, asCsv, _document.Version, _document.Formulas.Revision);
                ShowMessage(CsvGridData.ComputingFormulas + " Esc cancels", error: false);
                return false;
            }

            if (FormulaUnavailableMessage() is { } message)
            {
                ShowMessage(message, error: true);
                return false;
            }
        }

        return CopyRange(range, data, asCsv);
    }

    /// <summary>Serializes the scoped cells in view order and publishes the text if it fits.</summary>
    private bool CopyRange(GridRange range, CsvGridData data, bool asCsv)
    {
        CsvLayout layout = _document.Layout;
        Func<int, int, string> textOf = data.CopyReader();
        string? text = asCsv
            ? CsvCopy.Csv(range, textOf, layout.Delimiter, layout.QuoteAll, layout.Newline)
            : CsvCopy.Tab(range, textOf);
        if (text is null)
        {
            ShowMessage(TooLargeToCopyCells, error: true);
            return false;
        }

        long cells = (long)range.RowCount * range.ColumnCount;
        string noun = cells == 1 ? "1 cell" : $"{cells:N0} cells";
        CopyText(text, asCsv ? $"Copied {noun} as CSV" : $"Copied {noun}");
        return true;
    }

    /// <summary>Drops a superseded copy or completes it once the engine settles.</summary>
    private bool FinishFormulaCopy()
    {
        if (Stopped || _formulaCopy is not { } copy)
        {
            return false;
        }

        if (copy.Version != _document.Version || copy.FormulaRevision != _document.Formulas.Revision)
        {
            _formulaCopy = null;
            // Let the command that changed the document finish reporting its own result first.
            _invoke(() =>
            {
                if (!_disposed && !Stopped && _formulaCopy is null)
                {
                    ShowMessage(CopyDataChanged, error: true);
                }
            });
            return false;
        }

        if (_formulaEngine.State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex)
        {
            return false;
        }

        _formulaCopy = null;
        if (FormulaUnavailableMessage() is { } message)
        {
            ShowMessage(message, error: true);
            return true;
        }

        CopyRange(copy.Range, copy.Data, copy.AsCsv);
        return true;
    }

    /// <summary>Cancels a waiting copy without interrupting calculation.</summary>
    private bool CancelFormulaCopy()
    {
        if (_formulaCopy is null)
        {
            return false;
        }

        _formulaCopy = null;
        ShowMessage("Copy cancelled", error: false);
        return true;
    }

    // The cursor's cell as a range of one cell, kept on the grid's rows and columns.
    private GridRange CursorRange()
    {
        GridLayout layout = _model.Layout;
        int row = Math.Clamp(_model.Position.Row, 0, layout.RowCount - 1);
        int column = Math.Clamp(_model.Position.Column, 0, layout.ColumnCount - 1);
        return new GridRange(row, column, row, column);
    }

    // Writes the text to the terminal's clipboard when one OSC 52 sequence carries it, and to the application's clipboard, then says what was copied.
    private void CopyText(string text, string message)
    {
        if (Osc52.Fits(text))
        {
            WriteRaw(Osc52.Build(text));
        }

        App?.Clipboard?.TrySetClipboardData(text);
        ShowMessage(message, error: false);
    }

    // Ctrl+Enter: the cursor cell's whole value in the value viewer, titled with the column's name. Its Ctrl+C copies the text.
    private void ShowValue()
    {
        if (_model.Layout.RowCount > 0 && _model.Map[_model.Position.Column].IsFormula)
        {
            if (_formulaEngine.State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex)
            {
                ShowMessage(CsvGridData.ComputingFormulas, error: false);
                return;
            }

            if (_formulaEngine.State == FormulaEngineState.BasicModeNotSupported)
            {
                ShowMessage(BasicFormulaValues, error: true);
                return;
            }
        }

        if (_grid.CurrentValue() is not { } value)
        {
            return;
        }

        using var dialog = new ValueDialog(Ui, value.Title, value.Text, text => CopyText(text, "Copied the value"));
        Ui.Run(dialog);
    }
}
