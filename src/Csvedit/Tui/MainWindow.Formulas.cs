using System.Drawing;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

internal sealed partial class MainWindow
{
    /// <summary>The palette carrier for Insert formula column left.</summary>
    internal static readonly Key InsertFormulaLeftKey = Key.F7.WithAlt;

    /// <summary>The palette carrier for Insert formula column right.</summary>
    internal static readonly Key InsertFormulaRightKey = Key.F8.WithAlt;

    /// <summary>F9 requests recalculation of the stored formula columns.</summary>
    internal static readonly Key RecalculateKey = Key.F9;

    private FormulaField? _formulaField;
    private FormulaEngineState _lastFormulaState;

    /// <summary>Whether the previous engine notification reported a pending or active stored calculation.</summary>
    private bool _wasRecalculating;

    /// <summary>The column beside or under the field, with the A1 row and text captured when editing began.</summary>
    private sealed record FormulaField(ColumnId Anchor, bool? InsertLeft, int ShownRow, string Original);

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
        _formulaEngine.SetPageViewport(position.FirstRow, position.FirstColumn, _grid.Viewport.Width, _grid.Viewport.Height,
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

        string name = CsvGridData.Display(_model.Data.ColumnRawName(column)!);
        if (!_formulaEngine.TryGetPublishedValue(id, row, out FormulaValue value) &&
            (_document.FormulaMode == FormulaMode.Basic || _formulaEngine.State != FormulaEngineState.Ready))
        {
            return $"{name}: …";
        }

        Formula formula = _document.Formulas.Columns.First(item => item.Id == id).Formula;
        FormulaDisplay shown = FormulaFormatter.Format(formula, _model.Map.View, row + 1);
        string rowNote = shown.Row == row + 1 ? string.Empty : FormattableString.Invariant($" (row {shown.Row})");
        string text = row < _document.RowCount ? CsvGridData.Display(value.ToText()) : "…";
        string stale = _formulaEngine.IsStaleDependent(id) ? " · stale: F9 recalculates" : string.Empty;
        return $"{name}: {text} · {CsvGridData.Display(shown.Text)}{rowNote}{stale}";
    }

    /// <summary>Shows the reference row throughout an edit that started on a different row.</summary>
    private string? FormulaEditorStatus() =>
        _formulaField is { } edit && edit.ShownRow != _editRow + 1
            ? FormattableString.Invariant($"Formula as on row {edit.ShownRow}")
            : null;

    /// <summary>Opens an existing formula in the inline field with its references written for the editing row.</summary>
    private void EditFormula(int row, int column, ColumnId id, string? typed)
    {
        Formula definition = _document.Formulas.Columns.First(formula => formula.Id == id.Index).Formula;
        FormulaDisplay shown = FormulaFormatter.Format(definition, _model.Map.View, row + 1);
        OpenField(row, column, typed ?? shown.Text);
        if (_field is not null)
        {
            _formulaField = new FormulaField(id, null, shown.Row, shown.Text);
            RefreshBars();
        }
    }

    /// <summary>Opens the insertion editor without publishing a new column or modifying history.</summary>
    private void InsertFormula(bool left)
    {
        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            return;
        }

        CursorCell(out int row, out int cursorColumn);
        int column = _columnMenuTarget ?? cursorColumn;
        var edit = new FormulaField(_model.Map[column], left, row + 1, "=");
        if (FormulaFieldRect(row, column, left) is { } rect)
        {
            OpenField(row, column, edit.Original, rect);
            _formulaField = edit;
        }
    }

    /// <summary>Places an insertion field at the prospective column edge, including on the first line of an empty table.</summary>
    private Rectangle? FormulaFieldRect(int row, int column, bool left)
    {
        Rectangle? rect = _grid.CellRect(row, column);
        if (rect is null && _model.Layout.RowCount == 0 && _grid.CellRect(-1, column) is { } header)
        {
            rect = header with { Y = 1 };
        }

        if (rect is not { } anchor)
        {
            return null;
        }

        int width = Math.Min(10, _grid.Viewport.Width);
        int x = left ? anchor.X : anchor.Right + TextWidth.Columns(GridLayout.Separator);
        return new Rectangle(Math.Min(x, _grid.Viewport.Width - width), anchor.Y, width, 1);
    }

    /// <summary>Parses at the displayed reference row and commits the definition in one history step.</summary>
    private string? WriteFormula(FormulaField edit, CellField field, out ColumnId? inserted)
    {
        inserted = null;
        string text = field.Text;
        if (edit.InsertLeft is null && text == edit.Original)
        {
            return null;
        }

        FormulaSet set = _document.Formulas;
        ColumnMap map = _model.Map;
        IReadOnlyList<ColumnId> view = map.View;
        ColumnId own = edit.Anchor;
        int gap = -1;
        int indexInGap = 0;
        if (edit.InsertLeft is { } left)
        {
            if (map.ViewOf(edit.Anchor) is < 0)
            {
                return "The column beside the formula has changed.";
            }

            int at = map.ViewOf(edit.Anchor) + (left ? 0 : 1);
            gap = edit.Anchor.IsFormula
                ? set.Columns.First(column => column.Id == edit.Anchor.Index).Gap
                : edit.Anchor.Index - (left ? 1 : 0);
            indexInGap = set.Columns.Count(column => column.Gap == gap && map.ViewOf(ColumnId.Formula(column.Id)) < at);
            own = ColumnId.Formula(set.NextId);
            var prospectiveView = map.View.ToList();
            prospectiveView.Insert(at, own);
            view = prospectiveView;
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

        FormulaSet next = edit.InsertLeft is null
            ? set.ReplaceFormula(own.Index, formula)
            : set.Insert(gap, indexInGap, text[1..], formula);
        string? error = TryEditFormulas(next);
        if (error is null && edit.InsertLeft is not null)
        {
            inserted = own;
        }

        return error;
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
