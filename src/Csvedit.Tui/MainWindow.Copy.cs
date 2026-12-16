using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// The copy keys and the value viewer of the window: Ctrl+C copies the selection (or the cursor's cell) as tab-separated text, Alt+C as CSV in the
/// file's delimiter and quoting, Ctrl+A selects every cell in the active area, Ctrl+Enter shows the cursor cell's whole value, and Ctrl+Up and Ctrl+Down scroll one row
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

    /// <summary>Ctrl+A: selects every cell in the active area.</summary>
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
    private sealed record FormulaCopy(GridRange Range, CsvGridData Data, bool AsCsv, long Version, long FormulaRevision,
        ColumnMap? BasicMap = null, CancellationTokenSource? Cancellation = null);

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

        if (key == FillDownKey || (key == ValueKey && _model.Layout.RowCount > 0 && _model.Map[_model.Position.Column].IsFormula))
        {
            FillDown();
            return true;
        }

        if (key == ValueKey || key == ShowValuePaletteKey)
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
    private bool CopySelection(bool asCsv, GridRange? target = null)
    {
        if (_model.Layout.RowCount == 0)
        {
            return false;
        }

        GridRange range = target ?? _grid.SelectedRange ?? CursorRange();
        CsvGridData data = _model.Data;
        DropFormulaCopy();
        int[] formulaIds = Enumerable.Range(range.FirstColumn, range.ColumnCount).Select(column => _model.Map[column])
            .Where(column => column.IsFormula).Select(column => column.Index).ToArray();
        if (formulaIds.Length > 0)
        {
            if (_document.FormulaMode == FormulaMode.Basic)
            {
                var copy = new FormulaCopy(range, data, asCsv, _document.Version, _document.Formulas.Revision,
                    _model.Map, new CancellationTokenSource());
                _formulaCopy = copy;
                ShowMessage(CsvGridData.ComputingFormulas + " Esc cancels", error: false);
                _ = RunBasicCopy(copy, formulaIds, _document.Layout);
                return false;
            }

            if (_formulaEngine.State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex)
            {
                _formulaCopy = new FormulaCopy(range, data, asCsv, _document.Version, _document.Formulas.Revision);
                ShowMessage(CsvGridData.ComputingFormulas + " Esc cancels", error: false);
                return false;
            }

            if (_formulaEngine.Message is { } message)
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
        return PublishCopy(range, asCsv, text);
    }

    /// <summary>Writes the completed copy or reports that the serializer reached its limit.</summary>
    private bool PublishCopy(GridRange range, bool asCsv, string? text)
    {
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

    /// <summary>Serializes a basic-mode selection from one snapshot and posts its completion to the window.</summary>
    private async Task RunBasicCopy(FormulaCopy copy, int[] formulaIds, CsvLayout layout)
    {
        string? text = null;
        string? error = null;
        try
        {
            text = await _formulaEngine.CopyBasicAsync(copy.Range.FirstRow, copy.Range.LastRow, formulaIds,
                (snapshot, read, token) => SerializeBasicCopy(copy, layout, snapshot, read, token),
                (done, total) =>
                {
                    if (ReferenceEquals(_formulaCopy, copy))
                    {
                        ShowMessage(FormattableString.Invariant($"{CsvGridData.ComputingFormulas} {done}/{total} pages · Esc cancels"),
                            error: false);
                    }
                }, copy.Cancellation!.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            error = CopyDataChanged;
        }
        catch (Exception exception)
        {
            error = exception.Message;
        }

        _invoke(() =>
        {
            copy.Cancellation!.Dispose();
            if (!ReferenceEquals(_formulaCopy, copy)) return;
            _formulaCopy = null;
            if (_disposed) return;
            if (!IsCurrentCopy(copy)) ShowMessage(CopyDataChanged, error: true);
            else if (error is not null) ShowMessage(error, error: true);
            else PublishCopy(copy.Range, copy.AsCsv, text);
        });
    }

    /// <summary>Reads file and formula values on the copy worker and applies the clipboard text limit.</summary>
    private static string? SerializeBasicCopy(FormulaCopy copy, CsvLayout layout, DocumentSnapshot snapshot,
        Func<int, int, FormulaValue> read, CancellationToken cancellation)
    {
        using SnapshotReader reader = snapshot.OpenReader();
        int previousRow = -1;
        IReadOnlyList<string> fields = [];
        return copy.AsCsv
            ? CsvCopy.Csv(copy.Range, Text, layout.Delimiter, layout.QuoteAll, layout.Newline)
            : CsvCopy.Tab(copy.Range, Text);

        string Text(int row, int column)
        {
            cancellation.ThrowIfCancellationRequested();
            ColumnId id = copy.BasicMap![column];
            if (id.IsFormula) return read(id.Index, row).ToText();

            if (previousRow != row)
            {
                fields = snapshot.Fields(row, reader);
                previousRow = row;
            }

            return id.Index < fields.Count ? fields[id.Index] : string.Empty;
        }
    }

    /// <summary>Checks the captured document versions and, for a background copy, the captured view.</summary>
    private bool IsCurrentCopy(FormulaCopy copy) =>
        copy.Version == _document.Version && copy.FormulaRevision == _document.Formulas.Revision &&
        (copy.BasicMap is null || ReferenceEquals(copy.BasicMap, _model.Map));

    /// <summary>Drops a superseded copy or completes it once the engine settles.</summary>
    private bool FinishFormulaCopy()
    {
        if (_formulaCopy is not { } copy)
        {
            return false;
        }

        if (!IsCurrentCopy(copy))
        {
            DropFormulaCopy();
            // Let the command that changed the document finish reporting its own result first.
            _invoke(() =>
            {
                if (!_disposed && _formulaCopy is null)
                {
                    ShowMessage(CopyDataChanged, error: true);
                }
            });
            return false;
        }

        if (copy.BasicMap is not null) return false;

        if (_formulaEngine.State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex)
        {
            return false;
        }

        _formulaCopy = null;
        if (_formulaEngine.Message is { } message)
        {
            ShowMessage(message, error: true);
            return true;
        }

        CopyRange(copy.Range, copy.Data, copy.AsCsv);
        return true;
    }

    /// <summary>Drops a pending copy and cancels any private page calculation it started.</summary>
    private void DropFormulaCopy()
    {
        CancellationTokenSource? cancellation = _formulaCopy?.Cancellation;
        _formulaCopy = null;
        cancellation?.Cancel();
    }

    /// <summary>Cancels a waiting copy without interrupting grid calculation.</summary>
    private bool CancelFormulaCopy()
    {
        if (_formulaCopy is null)
        {
            return false;
        }

        DropFormulaCopy();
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

    /// <summary>Opens the value viewer for the cursor cell and reports when its displayed value is stale.</summary>
    private void ShowValue()
    {
        if (_model.Layout.RowCount == 0) return;
        CursorCell(out int row, out int column);
        ShowValue(row, column);
    }

    private void ShowValue(int row, int column)
    {
        bool stale = false;
        if (_model.Map[column] is { IsFormula: true } formula)
        {
            if (_formulaEngine.ColumnKind(formula.Index).Kind == FormulaColumnKind.Stored)
            {
                StoredFormulaState state = _formulaEngine.StoredState(formula.Index);
                if (state == StoredFormulaState.NoValues)
                {
                    ShowMessage(FormulaEngine.NoStoredValuesMessage, error: true);
                    return;
                }

                stale = state == StoredFormulaState.Stale;
            }

            stale |= _formulaEngine.IsStaleDependent(formula.Index);
            bool pending = _document.FormulaMode == FormulaMode.Basic
                ? !_formulaEngine.TryGetPublishedValue(formula.Index, row, out _)
                : _formulaEngine.State is FormulaEngineState.Computing or FormulaEngineState.WaitingForIndex;
            if (pending)
            {
                ShowMessage(CsvGridData.ComputingFormulas, error: false);
                return;
            }
        }

        if (stale)
        {
            ShowMessage(FormulaEngine.StaleValuesMessage, error: false);
        }

        // The viewer is in this window's tab. Nothing follows it: Esc closes it, and Ctrl+C copies through the callback while it is open.
        var dialog = new ValueDialog(Ui, _model.Data.Header(column), _model.Data.FullText(row, column), text =>
        {
            if (stale) ShowMessage(FormulaEngine.StaleValuesMessage, error: true);
            else CopyText(text, "Copied the value");
        });
        DialogScope.Show(Ui, this, dialog, _ => { });
    }
}
