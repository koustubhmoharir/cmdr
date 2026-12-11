using Csvedit.Core.Document;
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
        // F4b-2: Copy computed values in view order and wait for pending cells.
        IReadOnlyList<int> columns = _model.Map.FileColumns(Enumerable.Range(range.FirstColumn, range.ColumnCount));
        if (columns.Count != range.ColumnCount)
        {
            ShowMessage(FormulaActionUnavailable, error: true);
            return false;
        }

        var fileRange = new GridRange(range.FirstRow, columns[0], range.LastRow, columns[^1]);
        CsvLayout layout = _document.Layout;
        string? text = asCsv
            ? CsvCopy.Csv(fileRange, row => _document.Rows.Fields(row), layout.Delimiter, layout.QuoteAll, layout.Newline)
            : CsvCopy.Tab(fileRange, row => _document.Rows.Fields(row));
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
        // F4b-2: Display the full computed value, waiting for publication if needed.
        if (_model.Map[_model.Position.Column].IsFormula)
        {
            ShowMessage(FormulaActionUnavailable, error: true);
            return;
        }

        if (_grid.CurrentValue() is not { } value)
        {
            return;
        }

        using var dialog = new ValueDialog(Ui, value.Title, value.Text, text => CopyText(text, "Copied the value"));
        Ui.Run(dialog);
    }
}
