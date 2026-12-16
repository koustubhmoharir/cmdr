using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;
using Terminal.Gui.App;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    internal static readonly Key FormulaAreaKey = Key.F.WithAlt;
    internal static readonly Key FreezeSeparatorKey = Key.F.WithAlt.WithShift;
    internal static readonly Key SeparatorLeftKey = Key.CursorLeft.WithAlt.WithShift;
    internal static readonly Key SeparatorRightKey = Key.CursorRight.WithAlt.WithShift;

    /// <summary>F9 requests recalculation of the stored formula columns.</summary>
    internal static readonly Key RecalculateKey = Key.F9;

    internal static readonly Key FillDownKey = Key.F6.WithAlt;
    internal static readonly Key ShowValuePaletteKey = Key.F5.WithAlt;

    private FormulaField? _formulaField;
    private FormulaEngineState _lastFormulaState;

    /// <summary>Whether the previous engine notification reported a pending or active stored calculation.</summary>
    private bool _wasRecalculating;

    /// <summary>The column under the field, with the A1 row and text captured when editing began.</summary>
    private sealed record FormulaField(ColumnId Anchor, int ShownRow, string Original);

    /// <summary>Creates the formula engine with the window's UI dispatcher.</summary>
    private FormulaEngine CreateFormulaEngine(CsvDocument document)
    {
        var engine = new FormulaEngine(document, _invoke);
        engine.Changed += OnFormulaEngineChanged;
        return engine;
    }

    /// <summary>Redraws on publication and updates alignment when the engine settles.</summary>
    private void OnFormulaEngineChanged(object? sender, EventArgs args)
    {
        FormulaEngineState state = _formulaEngine.State;
        if (state != FormulaEngineState.Computing)
        {
            GridLayout previous = _model.Layout;
            _model.RefreshFormulaAlignment();
            if (!ReferenceEquals(previous, _model.Layout))
            {
                FollowField();
            }
        }

        bool failed = state is FormulaEngineState.TooCostly or FormulaEngineState.OverBudget or FormulaEngineState.Failed;
        bool stateChanged = state != _lastFormulaState;
        _lastFormulaState = state;
        bool finishedCopy = FinishFormulaCopy();
        bool recalculating = _formulaEngine.StoredProgress is not null;
        bool finishedRecalculation = _wasRecalculating && !recalculating;
        _wasRecalculating = recalculating;
        if (finishedRecalculation && _formulaEngine.StoredMessage is { } storedError)
        {
            ShowMessage(storedError, error: true);
        }
        else if (failed && stateChanged && !finishedCopy && _formulaEngine.Message is { } message)
        {
            ShowMessage(message, error: true);
        }

        _grid.Redraw();
        RefreshBars();
    }

    /// <summary>Starts stored calculation or shows the engine's reason for refusing it.</summary>
    private void RecalculateFormulas()
    {
        if (!_formulaEngine.Recalculate(out string? reason) && reason is not null)
        {
            ShowMessage(reason, error: true);
        }
    }

    /// <summary>Cancels a pending or active stored calculation and keeps its previously published values.</summary>
    private bool CancelRecalculation()
    {
        if (_formulaEngine.StoredProgress is null)
        {
            return false;
        }

        _formulaEngine.CancelStored();
        ShowMessage("Recalculation cancelled", error: false);
        return true;
    }

    /// <summary>Reports the latest progress delivered by the engine while stored calculation is pending or active.</summary>
    private string? RecalculationStatus() => _formulaEngine.StoredProgress switch
    {
        null => null,
        { TotalRows: 0 } => "Recalculating…",
        { } progress => FormattableString.Invariant($"Recalculating… {(int)(100m * progress.RowsDone / progress.TotalRows)}% — Esc cancels"),
    };

    /// <summary>Synchronizes formula page requests with the grid position after it has scrolled for drawing.</summary>
    private void UpdateFormulaViewport()
    {
        GridPosition position = _model.Position;
        int first = position.PinnedSeparatorX is null ? position.FirstColumn : position.FirstRightColumn;
        _formulaEngine.SetPageViewport(position.FirstRow, first, _grid.Viewport.Width, _grid.Viewport.Height,
            position.FrozenColumns);
    }

    /// <summary>Shows a formula's raw name, cell value and A1 expression in the status line.</summary>
    private string FormulaCursorText(int row, int column)
    {
        int id = _model.Map[column].Index;
        if (_formulaEngine.ColumnKind(id) is { Kind: FormulaColumnKind.Stored, Reason: { } reason })
        {
            string state = _formulaEngine.StoredState(id) switch
            {
                StoredFormulaState.Stale => " · stale: F9 recalculates",
                StoredFormulaState.NoValues => " · no values: F9 recalculates",
                StoredFormulaState.Computing => " · recalculating",
                _ => string.Empty,
            };
            return $"Stored column ({reason}){state}";
        }

        if (_formulaEngine.Message is { } unavailable)
        {
            return unavailable;
        }

        string name = _model.Data.ColumnRawName(column) is { Length: > 0 } raw
            ? CsvGridData.Display(raw) : CsvGridData.ColumnName(column);
        if (!_formulaEngine.TryGetPublishedValue(id, row, out FormulaValue value) &&
            (_document.FormulaMode == FormulaMode.Basic || _formulaEngine.State != FormulaEngineState.Ready))
        {
            return $"{name}: …";
        }

        Formula? formula = _document.Formulas.Columns.First(item => item.Id == id).FormulaAt(row);
        if (formula is null) return $"{name}: {CsvGridData.Display(value.ToText())}";
        FormulaDisplay shown = FormulaFormatter.Format(formula, _model.Map.View, row + 1);
        string rowNote = shown.Row == row + 1 ? string.Empty : FormattableString.Invariant($" (row {shown.Row})");
        string text = row < _document.RowCount ? CsvGridData.Display(value.ToText()) : "…";
        string stale = _formulaEngine.IsStaleDependent(id) ? " · stale: F9 recalculates" : string.Empty;
        return $"{name}: {text} · {CsvGridData.Display(shown.Text)}{rowNote}{stale}";
    }

    private bool _formulaPointMode;
    private (int Row, int Column, int Start, int Length, bool FixedColumn, bool FixedRow)? _formulaPick;
    private string? _formulaPickText;

    /// <summary>Shows the editor mode and the reference row when it differs from the edited row.</summary>
    private string? FormulaEditorStatus()
    {
        if (_formulaField is not { } edit) return null;
        string mode = _formulaPointMode ? "Reference" : "Edit";
        string row = edit.ShownRow != _editRow + 1
            ? FormattableString.Invariant($" · Formula as on row {edit.ShownRow}") : string.Empty;
        string? signature = _field is { } field
            ? FormulaCompletion.EnclosingSignature(field.Text, FormulaOffset(field.Text, field.InsertionPoint)) : null;
        return $"{mode} · F2 toggles{row}" + (signature is null ? string.Empty : $" · {signature}");
    }

    private void StartFormulaReferenceEditor()
    {
        _formulaPointMode = true;
        ResetFormulaPick();
        if (_field is { } field)
        {
            field.KeyHandler = HandleFormulaKey;
            field.ValueChanged += (_, _) => RefreshBars();
        }
        RefreshBars();
    }

    private void ResetFormulaPick()
    {
        _formulaPick = null;
        _formulaPickText = null;
        _grid.ReferenceCell = null;
    }

    private static int FormulaOffset(string text, int grapheme) =>
        TextWidth.Graphemes(text).Take(Math.Max(0, grapheme)).Sum(item => item.Length);

    private static int FormulaGrapheme(string text, int offset) =>
        TextWidth.Graphemes(text).TakeWhile(item => item.Offset + item.Length <= offset).Count();

    // The field can also change through mouse selection, paste, or programmatic edits.
    private void ValidateFormulaPick(CellField field)
    {
        if (_formulaPick is not { } pick) return;
        int caret = FormulaOffset(field.Text, field.InsertionPoint);
        if (field.Text != _formulaPickText || field.SelectedLength != 0 || caret != pick.Start + pick.Length ||
            FormulaReferences.At(field.Text, caret) is not { } reference ||
            reference.Start != pick.Start || reference.Length != pick.Length)
            ResetFormulaPick();
    }

    private bool HandleFormulaKey(Key key)
    {
        if (_field is not { } field || _formulaField is not { } edit) return false;
        if (key == Key.Space.WithCtrl)
        {
            CompleteFormulaFunction(field);
            return true;
        }
        // The field handles movement and editing after this callback; refresh with the new caret.
        _invoke(() => { if (ReferenceEquals(_field, field)) RefreshBars(); });
        if (key == Key.F2)
        {
            _formulaPointMode = !_formulaPointMode;
            ResetFormulaPick();
            RefreshBars();
            return true;
        }

        if (key == Key.F4)
        {
            CycleFormulaReference(field);
            return true;
        }

        int dr = key == Key.CursorUp ? -1 : key == Key.CursorDown ? 1 : 0;
        int dc = key == Key.CursorLeft ? -1 : key == Key.CursorRight ? 1 : 0;
        if (!_formulaPointMode || (dr == 0 && dc == 0))
        {
            ResetFormulaPick();
            return false;
        }

        PickFormulaReference(field, edit, dr, dc);
        return true;
    }

    private void CompleteFormulaFunction(CellField field)
    {
        int caret = FormulaOffset(field.Text, field.InsertionPoint);
        var word = FormulaCompletion.WordAt(field.Text, caret);
        string[] names = FormulaFunctions.Signatures.Keys
            .OrderBy(name => name.StartsWith(word.Prefix, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(name => name, StringComparer.Ordinal).ToArray();
        var dialog = new FormulaFunctionDialog(Ui, names);
        dialog.AnchorTo(field.FrameToScreen());

        // The picker is in this window's tab. Its answer goes into the field it was opened from, if that field is still open.
        DialogScope.Show(Ui, this, dialog, picked => InsertFormulaFunction(field, caret, names, picked.Result));
    }

    private void InsertFormulaFunction(CellField field, int caret, string[] names, int? picked)
    {
        if (_disposed || picked is not int index || !ReferenceEquals(_field, field)) return;
        string name = names[index];
        var result = FormulaCompletion.Insert(field.Text, caret, name, FormulaFunctions.Signatures[name]);
        ResetFormulaPick();
        field.Text = result.Text;
        field.ClearAllSelection();
        field.InsertionPoint = FormulaGrapheme(result.Text, result.Caret);
        RefreshBars();
    }

    private sealed class FormulaFunctionDialog : FilterListDialog
    {
        internal FormulaFunctionDialog(IApplication app, string[] names)
            : base(app, "Insert function", 60, names.Length, 0,
                (filter, _) => names.Select((name, index) => new FilterRow(index, FormulaFunctions.Signatures[name]))
                    .Where(row => row.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray(),
                singleClickAccepts: true)
        {
        }
    }

    private void CycleFormulaReference(CellField field)
    {
        ValidateFormulaPick(field);
        string text = field.Text;
        int caret = FormulaOffset(text, field.InsertionPoint);
        int anchor = field.SelectedStart < 0 ? caret : FormulaOffset(text, field.SelectedStart);
        var result = FormulaReferences.Cycle(text, anchor, caret);
        if (result.Text == text) return;
        field.Text = result.Text;
        field.ClearAllSelection();
        field.InsertionPoint = FormulaGrapheme(result.Text, result.Caret);
        if (result.Anchor != result.Caret) field.SelectedStart = FormulaGrapheme(result.Text, result.Anchor);
        if (_formulaPick is { } pick && FormulaReferences.At(result.Text, result.Caret) is { } reference)
        {
            _formulaPick = (pick.Row, pick.Column, reference.Start, reference.Length, reference.FixedColumn, reference.FixedRow);
            _formulaPickText = result.Text;
        }
        else if (_formulaPick is not null) ResetFormulaPick();
    }

    private void PickFormulaReference(CellField field, FormulaField edit, int dr, int dc)
    {
        ValidateFormulaPick(field);
        int rows = _model.Layout.RowCount;
        int columns = _model.Map.Count;
        if (rows == 0 || columns == 0) return;
        var previous = _formulaPick;
        string value = field.Text;
        int caretOffset = FormulaOffset(value, field.InsertionPoint);
        int anchorOffset = field.SelectedStart < 0 ? caretOffset : FormulaOffset(value, field.SelectedStart);
        int start, length;
        long originRow = previous?.Row ?? _editRow;
        int originColumn = previous?.Column ?? _editColumn;
        bool fixedColumn = false, fixedRow = false;
        if (previous is { } current)
        {
            (start, length, fixedColumn, fixedRow) = (current.Start, current.Length, current.FixedColumn, current.FixedRow);
        }
        else if (anchorOffset != caretOffset)
        {
            start = Math.Min(anchorOffset, caretOffset);
            length = Math.Abs(anchorOffset - caretOffset);
            if (start == 0 && value.StartsWith('=')) { start++; length--; }
        }
        else if (FormulaReferences.At(value, caretOffset) is { } reference)
        {
            (start, length, fixedColumn, fixedRow) = (reference.Start, reference.Length, reference.FixedColumn, reference.FixedRow);
            originColumn = reference.Column;
            originRow = reference.FixedRow ? reference.Row - 1L : (long)_editRow + reference.Row - edit.ShownRow;
        }
        else
        {
            start = caretOffset;
            length = 0;
        }

        int targetRow = (int)Math.Clamp(originRow + dr, 0, rows - 1);
        int targetColumn = (int)Math.Clamp((long)originColumn + dc, 0, columns - 1);
        int shownRow = fixedRow ? targetRow + 1 : edit.ShownRow + targetRow - _editRow;
        if (shownRow < 1) return;
        string replacement = (fixedColumn ? "$" : "") + CsvGridData.ColumnName(targetColumn) +
            (fixedRow ? "$" : "") + shownRow.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (value.Length == 0)
        {
            value = "=";
            start = 1;
        }
        value = value.Remove(start, length).Insert(start, replacement);
        field.Text = value;
        field.ClearAllSelection();
        field.InsertionPoint = FormulaGrapheme(value, start + replacement.Length);
        _formulaPick = (targetRow, targetColumn, start, replacement.Length, fixedColumn, fixedRow);
        _formulaPickText = value;
        _grid.ReferenceCell = (targetRow, targetColumn);
    }

    /// <summary>Opens an existing formula in the inline field with its references written for the editing row.</summary>
    private void EditFormula(int row, int column, ColumnId id, string? typed)
    {
        Formula? definition = _document.Formulas.Columns.First(formula => formula.Id == id.Index).FormulaAt(row);
        FormulaDisplay shown = definition is null ? new FormulaDisplay(string.Empty, row + 1) : FormulaFormatter.Format(definition, _model.Map.View, row + 1);
        OpenField(row, column, typed ?? shown.Text);
        if (_field is not null)
        {
            _formulaField = new FormulaField(id, shown.Row, shown.Text);
            StartFormulaReferenceEditor();
        }
    }

    private void SwitchFormulaArea()
    {
        _model.RememberColumn();
        if (!_model.Map.HasFormulas)
        {
            InsertFormulaColumns(0, 1, select: false);
            return;
        }

        _model.Position.ClearRange();
        _model.Position.Column = _model.OtherAreaColumn();
        SetColumnSelection([]);
    }

    private void InsertFormulaColumns(int index, int count, bool select = true)
    {
        if (TryEditFormulas(_document.Formulas.InsertEmpty(index, count)) is { } error)
        {
            ShowMessage(error, error: true);
            return;
        }
        DocumentChanged();
        int first = _model.Map.FileColumnCount + index;
        _model.Position.ClearRange();
        _model.Position.Column = first;
        SetColumnSelection(select ? Enumerable.Range(first, count) : []);
    }

    /// <summary>Parses at the displayed reference row and commits the definition in one history step.</summary>
    private string? WriteFormula(FormulaField edit, CellField field)
    {
        string text = field.Text;
        if (text == edit.Original)
        {
            return null;
        }

        FormulaSet set = _document.Formulas;
        ColumnMap map = _model.Map;
        IReadOnlyList<ColumnId> view = map.View;
        ColumnId own = edit.Anchor;
        if (string.IsNullOrWhiteSpace(text))
        {
            return TryEditFormulas(set.SetRange(own.Index, _editRow, _editRow, null));
        }

        FormulaParseResult parsed = FormulaParser.Parse(text, view, own, edit.ShownRow);
        if (parsed.Formula is not { } formula)
        {
            if (parsed.Position is { } position)
            {
                field.InsertionPoint = TextWidth.Graphemes(text).TakeWhile(grapheme => grapheme.Offset + grapheme.Length <= position).Count();
            }

            return parsed.Message;
        }

        return TryEditFormulas(set.SetRange(own.Index, _editRow, _editRow, formula));
    }

    private void FillDown()
    {
        if (!_document.Index.Complete)
        {
            ShowMessage("The file is still being read.", error: true);
            return;
        }
        if (_model.Layout.RowCount == 0) return;
        GridRange? selection = _grid.SelectedRange;
        if (_menuTarget is { } target && (OutsideSelectedRange || selection?.FirstColumn != target.Column ||
            selection?.LastColumn != target.Column)) selection = null;
        GridRange range = selection ?? MenuCellRange() ?? CursorRange();
        if (range.ColumnCount != 1 || !_model.Map[range.FirstColumn].IsFormula)
        {
            ShowMessage("Select one formula column to fill down", error: true);
            return;
        }
        int id = _model.Map[range.FirstColumn].Index;
        Formula? formula = _document.Formulas.Columns.First(column => column.Id == id).FormulaAt(range.FirstRow);
        if (formula is null)
        {
            ShowMessage("The first cell has no formula", error: true);
            return;
        }
        int last = selection is null ? _document.RowCount - 1 : range.LastRow;
        string? error = TryEditFormulas(_document.Formulas.SetRange(id, range.FirstRow, last, formula));
        if (error is not null) ShowMessage(error, error: true);
        else DocumentChanged();
    }

    /// <summary>Applies a session-only step, including in a read-only file.</summary>
    private string? TryEditFormulas(FormulaSet next)
    {
        if (BusyMessage() is { } busy)
        {
            return busy;
        }

        try
        {
            _document.EditFormulas(next);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }
}
