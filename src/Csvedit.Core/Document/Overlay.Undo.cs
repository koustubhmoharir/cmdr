using Csvedit.Core.Formulas;

namespace Csvedit.Core.Document;

/// <summary>
/// Undo and redo of the overlay. Each operation records its changes; a change knows how to do and how to revert itself, and
/// the raw mutators keep <see cref="Overlay.EstimatedBytes"/> up to date. A new operation clears the redo steps.
/// </summary>
public sealed partial class Overlay
{
    /// <summary>One undo step: its changes in order, and the estimated bytes it holds.</summary>
    private sealed record Step(List<Change> Changes, long Bytes, bool IsFormula, bool IsStructural)
    {
        /// <summary>Where the cursor was on the other side of the step: before it while it can be undone, after it while it can be redone.</summary>
        public CellPlace? Place { get; set; }
    }

    /// <summary>Gives the place of the cursor, for the steps to keep; null without a view.</summary>
    internal Func<CellPlace?>? Cursor { get; set; }

    /// <summary>The place that the step undone or redone last kept, or null.</summary>
    internal CellPlace? StepPlace { get; private set; }

    // Takes the place that a step kept, and leaves the cursor's present one for the way back.
    private void SwapPlace(Step step)
    {
        StepPlace = step.Place;
        step.Place = Cursor?.Invoke();
    }

    /// <summary>Notifies the document when a committed step changes row positions or replaces content.</summary>
    internal Action? StructureChanged { get; set; }

    /// <summary>Gets whether collapsing this overlay can discard structural steps.</summary>
    internal bool HasStructuralSteps => _structuralSteps > 0;

    private int _structuralSteps;

    /// <summary>Records a structural step in either direction.</summary>
    private void CountStructuralStep(Step step, int direction)
    {
        if (!step.IsStructural) return;
        _structuralSteps += direction;
        StructureChanged?.Invoke();
    }

    private readonly List<Step> _undo = [];
    private readonly List<Step> _redo = [];

    /// <summary>The changes of the operation being applied; null outside an operation.</summary>
    private List<Change>? _pending;

    private long _editBytes;
    private long _insertedBytes;
    private long _historyBytes;
    // Formula steps use the same log but count only towards the cross-generation memory budget.
    private long _formulaHistoryBytes;

    /// <summary>True when there is a step to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>True when there is a step to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The number of steps that can be undone.</summary>
    public int UndoSteps => _undo.Count;

    /// <summary>
    /// Drops the redo steps. A generation that is replaced by a new one cannot be redone into, so its redo steps go with it.
    /// </summary>
    internal void DropRedo()
    {
        foreach (Step dropped in _redo)
        {
            CountStep(dropped, -dropped.Bytes);
        }

        _redo.Clear();
    }

    /// <summary>Installs a changed formula set as one step of the overlay's history.</summary>
    internal void EditFormulas(FormulaSet next) => Mutate(() => Apply(new FormulaChange(Formulas, next)));

    /// <summary>Undoes the last step. Returns false when there is none.</summary>
    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        Step step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        for (int i = step.Changes.Count - 1; i >= 0; i--)
        {
            step.Changes[i].Revert(this);
        }

        _redo.Add(step);
        SwapPlace(step);
        CountStructuralStep(step, -1);
        Version++;
        return true;
    }

    /// <summary>Redoes the last undone step. Returns false when there is none.</summary>
    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }

        Step step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        foreach (Change change in step.Changes)
        {
            change.Do(this);
        }

        _undo.Add(step);
        SwapPlace(step);
        CountStructuralStep(step, 1);
        Version++;
        return true;
    }

    /// <summary>Runs one operation. Its changes are recorded as one step, or it leaves nothing behind when it throws.</summary>
    private void Mutate(Action body, bool replacesContent = false)
    {
        _pending = [];
        try
        {
            body();
            Commit(replacesContent);
        }
        catch
        {
            if (_pending is { } changes)
            {
                for (int i = changes.Count - 1; i >= 0; i--)
                {
                    changes[i].Revert(this);
                }
            }

            _pending = null;
            throw;
        }
    }

    private void Apply(Change change)
    {
        change.Do(this);
        _pending!.Add(change);
    }

    private void Commit(bool replacesContent)
    {
        List<Change> changes = _pending!;
        _pending = null;
        if (changes.Count == 0)
        {
            return;
        }

        long bytes = 64;
        foreach (Change change in changes)
        {
            bytes += change.HeldBytes;
        }

        DropRedo();
        var step = new Step(changes, bytes, changes[0] is FormulaChange,
            replacesContent || changes.Exists(change => change is SpliceChange)) { Place = Cursor?.Invoke() };
        _undo.Add(step);
        CountStep(step, bytes);
        CountStructuralStep(step, 1);
        Version++;
    }

    /// <summary>Adds or removes a step's bytes from its part of the history estimate.</summary>
    private void CountStep(Step step, long bytes)
    {
        if (step.IsFormula) _formulaHistoryBytes += bytes;
        else _historyBytes += bytes;
    }

    private void RawSplice(int index, Piece[] removed, Piece[] added)
    {
        foreach (Piece piece in removed)
        {
            _insertedBytes -= InsertedPieceBytes(piece);
        }

        _pieces.RemoveRange(index, removed.Length);
        _pieces.InsertRange(index, added);
        foreach (Piece piece in added)
        {
            _insertedBytes += InsertedPieceBytes(piece);
        }

        _startsValid = false;
    }

    private void RawSetEdit(int baseRow, int baseWidth, string?[]? edit)
    {
        string?[]? old = EditOrNull(baseRow);
        _editBytes += EditCost(edit) - EditCost(old);
        if (edit is null)
        {
            _edits.Remove(baseRow);
        }
        else
        {
            _edits[baseRow] = new BaseEdit(edit, baseWidth);
        }
    }

    private void RawSetInserted(InsertedRow row, string[] fields)
    {
        _insertedBytes += FieldsBytes(fields) - FieldsBytes(row.Fields);
        row.Fields = fields;
    }

    private void RawSetHeader(string?[]? edit)
    {
        _editBytes += EditCost(edit) - EditCost(_headerEdit);
        _headerEdit = edit;
    }

    private void RawSetSkipped(string? text)
    {
        _editBytes += TextBytes(text) - TextBytes(_skipped);
        _skipped = text;
    }

    private static long TextBytes(string? text) => text is null ? 0 : 24 + 2L * text.Length;

    private static long FieldsBytes(string?[] fields)
    {
        long total = 0;
        foreach (string? field in fields)
        {
            total += TextBytes(field);
        }

        return total;
    }

    /// <summary>An edit array: 64 for the entry, and its strings.</summary>
    private static long EditCost(string?[]? edit) => edit is null ? 0 : 64 + FieldsBytes(edit);

    private static long EditTextBytes(string?[]? edit) => edit is null ? 0 : FieldsBytes(edit);

    /// <summary>An inserted row: 48 for the row, and its strings.</summary>
    private static long RowBytes(InsertedRow row) => 48 + FieldsBytes(row.Fields);

    /// <summary>The bytes of the inserted rows in a piece (the piece's own 48 is counted by the piece count).</summary>
    private static long InsertedPieceBytes(Piece piece)
    {
        if (piece is not InsertedPiece inserted)
        {
            return 0;
        }

        long total = 0;
        foreach (InsertedRow row in inserted.Rows)
        {
            total += RowBytes(row);
        }

        return total;
    }

    /// <summary>The strings a piece holds, for an undo step.</summary>
    private static long PieceTextBytes(Piece piece)
    {
        if (piece is not InsertedPiece inserted)
        {
            return 0;
        }

        long total = 0;
        foreach (InsertedRow row in inserted.Rows)
        {
            total += FieldsBytes(row.Fields);
        }

        return total;
    }

    /// <summary>One change of an operation: how to do it and how to revert it.</summary>
    private abstract class Change
    {
        /// <summary>The estimated bytes of the strings this change holds (its old and new values).</summary>
        public abstract long HeldBytes { get; }

        public abstract void Do(Overlay overlay);

        public abstract void Revert(Overlay overlay);
    }

    /// <summary>Replaces the formula set without making a structural edit to the CSV overlay.</summary>
    private sealed class FormulaChange(FormulaSet before, FormulaSet after) : Change
    {
        /// <summary>Estimates the bytes of both sets, including definitions they share.</summary>
        public override long HeldBytes => before.EstimatedBytes + after.EstimatedBytes;

        /// <summary>Installs the edited set.</summary>
        public override void Do(Overlay overlay) => overlay.Formulas = after;

        /// <summary>Restores the previous set.</summary>
        public override void Revert(Overlay overlay) => overlay.Formulas = before;
    }

    /// <summary>Replaces <c>removed</c> pieces at <c>index</c> by <c>added</c>.</summary>
    private sealed class SpliceChange(int index, Piece[] removed, Piece[] added) : Change
    {
        public override long HeldBytes
        {
            get
            {
                long total = 0;
                foreach (Piece piece in removed)
                {
                    total += PieceTextBytes(piece);
                }

                foreach (Piece piece in added)
                {
                    total += PieceTextBytes(piece);
                }

                return total;
            }
        }

        public override void Do(Overlay overlay) => overlay.RawSplice(index, removed, added);

        public override void Revert(Overlay overlay) => overlay.RawSplice(index, added, removed);
    }

    /// <summary>The edit of a base row, from one whole array to another (null: no edit).</summary>
    private sealed class BaseEditChange(int baseRow, int baseWidth, string?[]? before, string?[]? after) : Change
    {
        public override long HeldBytes => EditTextBytes(before) + EditTextBytes(after);

        public override void Do(Overlay overlay) => overlay.RawSetEdit(baseRow, baseWidth, after);

        public override void Revert(Overlay overlay) => overlay.RawSetEdit(baseRow, baseWidth, before);
    }

    /// <summary>The fields of an inserted row, from one array to another.</summary>
    private sealed class InsertedFieldsChange(InsertedRow row, string[] before, string[] after) : Change
    {
        public override long HeldBytes => FieldsBytes(before) + FieldsBytes(after);

        public override void Do(Overlay overlay) => overlay.RawSetInserted(row, after);

        public override void Revert(Overlay overlay) => overlay.RawSetInserted(row, before);
    }

    /// <summary>The header edit, from one array to another.</summary>
    private sealed class HeaderChange(string?[]? before, string?[]? after) : Change
    {
        public override long HeldBytes => EditTextBytes(before) + EditTextBytes(after);

        public override void Do(Overlay overlay) => overlay.RawSetHeader(after);

        public override void Revert(Overlay overlay) => overlay.RawSetHeader(before);
    }

    /// <summary>The skipped-lines text, from one value to another.</summary>
    private sealed class SkippedChange(string? before, string? after) : Change
    {
        public override long HeldBytes => TextBytes(before) + TextBytes(after);

        public override void Do(Overlay overlay) => overlay.RawSetSkipped(after);

        public override void Revert(Overlay overlay) => overlay.RawSetSkipped(before);
    }
}
