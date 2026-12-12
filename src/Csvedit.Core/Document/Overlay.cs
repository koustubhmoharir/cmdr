using Csvedit.Core.Csv;
using Csvedit.Core.Formulas;

namespace Csvedit.Core.Document;

/// <summary>One cell to set: its document row and column (zero-based) and its new value.</summary>
/// <param name="Row">The document row.</param>
/// <param name="Column">The column, which must be a cell of the row.</param>
/// <param name="Value">The new value of the cell.</param>
public readonly record struct CellWrite(int Row, int Column, string Value);

/// <summary>
/// The edit overlay of one generation: the document's rows as a sequence of pieces (runs of base rows and runs of inserted
/// rows), the edits of base rows, the header and skipped-lines edits, and the undo and redo steps.
/// <para>
/// Pieces. At most one piece is an open base piece: the base rows not yet indexed, from its first row to the end of the base.
/// Its count follows <see cref="IBaseRows.RowCount"/>, so rows indexed later join it where it sits in the sequence. Splitting a
/// piece leaves the tail of the open piece open. Inserted pieces are never empty; an insertion at the end of the document goes
/// after the open piece, so base rows that arrive later still come before the rows inserted at the end.
/// </para>
/// <para>
/// Each public operation is one undo step, or nothing when it changes nothing. A refused operation throws
/// <see cref="CsvEditException"/> and changes nothing. Undo and redo are in the companion file. Memory is estimated by
/// <see cref="EstimatedBytes"/>; consolidation is a later step and is not done here.
/// </para>
/// <para>UI thread only. Pure: no I/O, no threads. The overlay reads the base through <see cref="IBaseRows"/>.</para>
/// </summary>
public sealed partial class Overlay : IDocumentRows
{
    /// <summary>The estimated size above which the document consolidates (32 MB).</summary>
    public const long BudgetBytes = 32L * 1024 * 1024;

    private const string TruncatedMessage = "The value is longer than 32,767 characters and cannot be edited.";
    private const string HiddenFieldsMessage = "This row has more than 1,000 fields; its field count cannot change.";
    private const string DuplicateLossMessage =
        "A row with a value longer than 32,767 characters or more than 1,000 fields cannot be duplicated: the copy would lose data.";
    private const string NoHeaderMessage = "The file has no header row.";

    private readonly IBaseRows _base;
    private readonly long _budgetBytes;

    /// <summary>The pieces in document order. The open piece is stored with Count 0; <see cref="Pieces"/> reports its count.</summary>
    private readonly List<Piece> _pieces = [new BasePiece(0, 0, true)];

    /// <summary>An edited base row and its original width. Nulls beyond that width represent implicit empty gap fields.</summary>
    private readonly record struct BaseEdit(string?[] Fields, int BaseWidth)
    {
        public string?[] CopyFields()
        {
            var copy = (string?[])Fields.Clone();
            for (int i = BaseWidth; i < copy.Length; i++) copy[i] ??= string.Empty;
            return copy;
        }
    }
    private readonly Dictionary<int, BaseEdit> _edits = [];

    private string?[]? _headerEdit;
    private string? _skipped;

    /// <summary>First document row of each piece, and the row count last; valid while <see cref="_startsValid"/> and the base count matches.</summary>
    private long[] _starts = [0];
    private bool _startsValid;
    private int _startsBaseRows = -1;

    /// <summary>Creates the overlay of a base: one open base piece from row 0 that follows the base's row count.</summary>
    /// <param name="baseRows">The base rows. Not disposed by the overlay.</param>
    /// <param name="budgetBytes">The estimated size above which <see cref="OverBudget"/> is true (<see cref="BudgetBytes"/> by default).</param>
    public Overlay(IBaseRows baseRows, long budgetBytes = BudgetBytes) : this(baseRows, budgetBytes, FormulaSet.Empty)
    {
    }

    /// <summary>Creates an overlay with the formula set inherited from its generation.</summary>
    internal Overlay(IBaseRows baseRows, long budgetBytes, FormulaSet initialFormulas)
    {
        ArgumentNullException.ThrowIfNull(baseRows);
        ArgumentOutOfRangeException.ThrowIfNegative(budgetBytes);
        _base = baseRows;
        _budgetBytes = budgetBytes;
        InitialFormulas = Formulas = initialFormulas;
    }

    /// <summary>The formula set at the start of this generation.</summary>
    public FormulaSet InitialFormulas { get; }

    /// <summary>The formula set after applying the current history steps.</summary>
    public FormulaSet Formulas { get; private set; }

    /// <summary>Incremented by every change, undo and redo. Growth of the base is not a change.</summary>
    public long Version { get; private set; }

    /// <summary>The number of document rows.</summary>
    public int RowCount => checked((int)Starts()[^1]);

    /// <summary>The pieces in document order. The open piece's count is the base rows indexed now.</summary>
    public IReadOnlyList<Piece> Pieces
    {
        get
        {
            int baseRows = _base.RowCount;
            return _pieces
                .Select(p => p is BasePiece { IsOpen: true } open ? open with { Count = baseRows - open.FirstRow } : p)
                .ToList();
        }
    }

    /// <summary>The header fields with the header edit applied; empty when the file has no header row.</summary>
    public IReadOnlyList<string> HeaderFields => _base.Header is { } header ? Merge(header, _headerEdit) : Array.Empty<string>();

    /// <summary>A copy of the header edit (null entries are the original fields), or null when the header is unchanged.</summary>
    public string?[]? HeaderEdit => (string?[]?)_headerEdit?.Clone();

    /// <summary>The replacement text of the skipped lines, or null when they are unchanged.</summary>
    public string? SkippedText => _skipped;

    /// <summary>A copy of the edit of base row <paramref name="baseRow"/> (null entries are the original fields), or null when it is not edited.</summary>
    public string?[]? EditOf(int baseRow) => _edits.TryGetValue(baseRow, out BaseEdit edit) ? edit.CopyFields() : null;

    /// <summary>The document row's identity.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document.</exception>
    public RowRef Resolve(int row)
    {
        CheckRow(row);
        Locate(row, out int index, out long offset);
        return _pieces[index] switch
        {
            BasePiece basePiece => new BaseRowRef(basePiece.FirstRow + (int)offset),
            InsertedPiece inserted => inserted.Rows[(int)offset],
            _ => throw new InvalidOperationException("Unknown piece."),
        };
    }

    /// <summary>The fields of a document row: an inserted row's fields, or a base row's fields with its edit applied.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document.</exception>
    public IReadOnlyList<string> Fields(int row) => FieldsArray(row);

    /// <summary>What the cell shows beyond its value.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document, or the column is negative.</exception>
    public CellState Cell(int row, int column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        RowRef rowRef = Resolve(row);
        if (rowRef is InsertedRow inserted)
        {
            return CellState.Edited | (column >= inserted.Fields.Length ? CellState.Missing : CellState.None);
        }

        int baseRow = ((BaseRowRef)rowRef).BaseRow;
        CsvRecord record = _base.Record(baseRow);
        string?[]? edit = EditOrNull(baseRow);
        bool edited = edit is not null && column < edit.Length && (edit[column] is not null || column >= record.Fields.Length);
        CellState state = CellState.None;
        if (edited)
        {
            state |= CellState.Edited;
        }

        if (column >= FieldCount(record, edit))
        {
            state |= CellState.Missing;
        }
        else if (!edited && Array.BinarySearch(record.Truncated, column) >= 0)
        {
            state |= CellState.Truncated;
        }

        return state;
    }

    /// <summary>True when the row is an inserted row.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document.</exception>
    public bool IsInserted(int row) => Resolve(row) is InsertedRow;

    /// <summary>True when the base record is malformed and the row is not edited (an edit makes it well-formed).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document.</exception>
    public bool IsMalformed(int row) => MalformedReason(row) is not null;

    /// <summary>The reading error of a malformed row that is not edited; null otherwise.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document.</exception>
    public string? MalformedReason(int row)
    {
        RowRef rowRef = Resolve(row);
        if (rowRef is not BaseRowRef baseRef || _edits.ContainsKey(baseRef.BaseRow))
        {
            return null;
        }

        return _base.Record(baseRef.BaseRow).Error;
    }

    /// <summary>The fields of the row the reader did not return (0 for inserted rows).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the document.</exception>
    public int HiddenFields(int row) => Resolve(row) is BaseRowRef baseRef ? _base.Record(baseRef.BaseRow).HiddenFields : 0;

    /// <summary>The base record of a base row; null for an inserted row.</summary>
    public CsvRecord? BaseRecord(RowRef rowRef)
    {
        ArgumentNullException.ThrowIfNull(rowRef);
        return rowRef is BaseRowRef baseRef ? _base.Record(baseRef.BaseRow) : null;
    }

    /// <summary>Sets a rectangular block of cells starting at (<paramref name="row"/>, <paramref name="column"/>).</summary>
    /// <remarks>
    /// Block rows past the end of the document are appended as inserted rows, each with the default width (see
    /// <see cref="InsertRows"/>). A value equal to the current one is not an edit. Setting a missing cell appends empty fields up
    /// to it. Setting a base field back to its original value removes its edit.
    /// </remarks>
    /// <exception cref="CsvEditException">A truncated value would change, or a row with hidden fields would gain or lose columns.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The row is past the end (more than one row past it) or the column is negative.</exception>
    public void SetCells(int row, int column, IReadOnlyList<IReadOnlyList<string>> block)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        int rowCount = RowCount;
        if (row > rowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        // Plan first; every refusal is thrown here, before anything changes.
        int existing = Math.Min(block.Count, rowCount - row);
        var writesByRow = new Dictionary<RowRef, List<(int Column, string Value)>>();
        for (int i = 0; i < existing; i++)
        {
            RowRef target = Resolve(row + i);
            if (!writesByRow.TryGetValue(target, out List<(int Column, string Value)>? writes))
            {
                writes = [];
                writesByRow[target] = writes;
            }

            for (int j = 0; j < block[i].Count; j++)
            {
                writes.Add((column + j, block[i][j]));
            }
        }

        var added = new List<InsertedRow>();
        int width = NewRowWidth();
        for (int i = existing; i < block.Count; i++)
        {
            IReadOnlyList<string> cells = block[i];
            string[] fields = EmptyFields(Math.Max(width, column + cells.Count));
            for (int j = 0; j < cells.Count; j++)
            {
                fields[column + j] = cells[j];
            }

            added.Add(new InsertedRow(fields));
        }

        CommitCells(writesByRow, added);
    }

    /// <summary>
    /// Sets sparse existing cells, all of them as one undo step. The rules are those of <see cref="SetCells"/>: a value equal to the current
    /// one is not an edit, and setting a base field back to its original value removes its edit. Only cells that exist are set, so a cell
    /// past its row's field count is refused rather than appended.
    /// </summary>
    /// <remarks>
    /// Nothing changes when the writes change nothing (no undo step), and nothing changes when one of them is refused.
    /// </remarks>
    /// <param name="writes">The cells to set, with their document row and column. A cell given twice takes the later value.</param>
    /// <exception cref="CsvEditException">A truncated value would change.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A row is outside the document, or a column is negative or not a cell of its row.</exception>
    public void SetCellValues(IReadOnlyList<CellWrite> writes) => SetCellValues(writes, replacesContent: false);

    /// <summary>Applies cell writes and optionally marks their undo step as a content replacement.</summary>
    internal void SetCellValues(IReadOnlyList<CellWrite> writes, bool replacesContent)
    {
        ArgumentNullException.ThrowIfNull(writes);
        var writesByRow = new Dictionary<RowRef, List<(int Column, string Value)>>();
        foreach (CellWrite write in writes)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(write.Row);
            ArgumentOutOfRangeException.ThrowIfNegative(write.Column);
            if (write.Row >= RowCount)
            {
                throw new ArgumentOutOfRangeException(nameof(writes), "The row is outside the document.");
            }

            RowRef target = Resolve(write.Row);
            if (write.Column >= FieldCountOf(target))
            {
                throw new ArgumentOutOfRangeException(nameof(writes), "The cell is not in its row.");
            }

            if (!writesByRow.TryGetValue(target, out List<(int Column, string Value)>? rowWrites))
            {
                rowWrites = [];
                writesByRow[target] = rowWrites;
            }

            rowWrites.Add((write.Column, write.Value));
        }

        CommitCells(writesByRow, [], replacesContent);
    }

    /// <summary>The number of fields of a row: an inserted row's fields, or a base row's fields with its edit applied.</summary>
    private int FieldCountOf(RowRef rowRef) => rowRef is InsertedRow inserted
        ? inserted.Fields.Length
        : FieldCount(_base.Record(((BaseRowRef)rowRef).BaseRow), EditOrNull(((BaseRowRef)rowRef).BaseRow));

    /// <summary>
    /// Plans the writes of the rows (base or inserted) and the rows appended to the end, then applies them as one undo step. Throws, with
    /// nothing changed, when a write is refused; does nothing when the writes change nothing.
    /// </summary>
    private void CommitCells(Dictionary<RowRef, List<(int Column, string Value)>> writesByRow, List<InsertedRow> added,
        bool replacesContent = false)
    {
        var baseEdits = new List<(int Row, int Width, string?[]? Before, string?[]? After)>();
        var insertedEdits = new List<(InsertedRow Row, string[] Before, string[] After)>();
        foreach (KeyValuePair<RowRef, List<(int Column, string Value)>> entry in writesByRow)
        {
            if (entry.Key is BaseRowRef baseRef)
            {
                string?[]? edit = EditOrNull(baseRef.BaseRow);
                var record = _base.Record(baseRef.BaseRow);
                if (PlanBaseEdit(record, edit, entry.Value, out string?[]? after, sparseGaps: true))
                {
                    baseEdits.Add((baseRef.BaseRow, record.Fields.Length, edit, after));
                }
            }
            else
            {
                var inserted = (InsertedRow)entry.Key;
                if (PlanInsertedFields(inserted.Fields, entry.Value, out string[] afterFields))
                {
                    insertedEdits.Add((inserted, inserted.Fields, afterFields));
                }
            }
        }

        if (baseEdits.Count == 0 && insertedEdits.Count == 0 && added.Count == 0)
        {
            return;
        }

        Mutate(() =>
        {
            if (added.Count > 0)
            {
                int at = RowCount;
                Apply(new SpliceChange(Boundary(at), [], [new InsertedPiece(added)]));
                ApplyFormulas(Formulas.InsertRows(at, added.Count));
            }

            foreach (var edit in baseEdits)
            {
                Apply(new BaseEditChange(edit.Row, edit.Width, edit.Before, edit.After));
            }

            foreach (var edit in insertedEdits)
            {
                Apply(new InsertedFieldsChange(edit.Row, edit.Before, edit.After));
            }
        }, replacesContent);
    }

    /// <summary>Inserts <paramref name="count"/> empty rows at document position <paramref name="at"/>.</summary>
    /// <remarks>Each new row has max(1, the base's largest field count, the header's field count) empty fields.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">The position is outside 0..RowCount, or the count is below 1.</exception>
    public void InsertRows(int at, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        if (at > RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(at));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        int width = NewRowWidth();
        var rows = new InsertedRow[count];
        for (int i = 0; i < count; i++)
        {
            rows[i] = new InsertedRow(EmptyFields(width));
        }

        Mutate(() =>
        {
            SplitAt(at);
            Apply(new SpliceChange(Boundary(at), [], [new InsertedPiece(rows)]));
            ApplyFormulas(Formulas.InsertRows(at, count));
        });
    }

    /// <summary>Deletes <paramref name="count"/> rows from <paramref name="first"/>. The base edits of deleted rows are kept for undo.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The rows are not all in the document, or the count is below 1.</exception>
    public void DeleteRows(int first, int count)
    {
        CheckRange(first, count);
        Mutate(() =>
        {
            SplitAt(first);
            SplitAt(first + count);
            int a = LowerBoundRow(first);
            int b = LowerBoundRow(first + count);
            Piece[] removed = _pieces.GetRange(a, b - a).ToArray();
            // The open piece must stay in the sequence, empty, to receive the base rows that arrive later.
            Piece[] added = removed.Any(p => p is BasePiece { IsOpen: true })
                ? [new BasePiece(_base.RowCount, 0, true)]
                : Array.Empty<Piece>();
            Apply(new SpliceChange(a, removed, added));
            ApplyFormulas(Formulas.DeleteRows(first, count));
        });
    }

    /// <summary>
    /// Moves <paramref name="count"/> rows from <paramref name="first"/> so that the block's first row ends at document position
    /// <paramref name="to"/> (after the block is removed). Moving a block to where it is changes nothing.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The rows or the position are outside the document, or the count is below 1.</exception>
    public void MoveRows(int first, int count, int to)
    {
        CheckRange(first, count);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        if (to > RowCount - count)
        {
            throw new ArgumentOutOfRangeException(nameof(to));
        }

        if (to == first)
        {
            return;
        }

        Mutate(() =>
        {
            SplitAt(first);
            SplitAt(first + count);
            int a = LowerBoundRow(first);
            int b = LowerBoundRow(first + count);
            Piece[] block = _pieces.GetRange(a, b - a).ToArray();
            Apply(new SpliceChange(a, block, Array.Empty<Piece>()));
            SplitAt(to);
            Apply(new SpliceChange(Boundary(to), Array.Empty<Piece>(), block));
            ApplyFormulas(Formulas.MoveRows(first, count, to));
        });
    }

    /// <summary>Copies <paramref name="count"/> rows from <paramref name="first"/> as inserted rows right after the block.</summary>
    /// <remarks>
    /// The copies take the rows' current fields. A row with a truncated value or hidden fields is refused: its copy would lose the
    /// cut text or the fields past the limit.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The rows are not all in the document, or the count is below 1.</exception>
    /// <exception cref="CsvEditException">A row has a truncated value or hidden fields.</exception>
    public void DuplicateRows(int first, int count)
    {
        CheckRange(first, count);
        var copies = new InsertedRow[count];
        for (int i = 0; i < count; i++)
        {
            if (Resolve(first + i) is BaseRowRef baseRef && _base.Record(baseRef.BaseRow) is { } record
                && (record.Truncated.Length > 0 || record.HiddenFields > 0))
            {
                throw new CsvEditException(DuplicateLossMessage);
            }

            copies[i] = new InsertedRow(FieldsArray(first + i));
        }

        int at = first + count;
        Mutate(() =>
        {
            SplitAt(at);
            Apply(new SpliceChange(Boundary(at), [], [new InsertedPiece(copies)]));
            ApplyFormulas(Formulas.DuplicateRows(first, count));
        });
    }

    /// <summary>Records a row transformation of formulas in the current structural step.</summary>
    private void ApplyFormulas(FormulaSet next)
    {
        if (!ReferenceEquals(Formulas, next))
        {
            Apply(new FormulaChange(Formulas, next));
        }
    }

    /// <summary>Sets header cells from <paramref name="column"/> on. Refused when the file has no header row.</summary>
    /// <exception cref="CsvEditException">The file has no header row, or a truncated or hidden-field rule refuses the change.</exception>
    public void SetHeaderCells(int column, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfNegative(column);
        CsvRecord header = _base.Header ?? throw new CsvEditException(NoHeaderMessage);
        var writes = new List<(int Column, string Value)>();
        for (int j = 0; j < values.Count; j++)
        {
            writes.Add((column + j, values[j]));
        }

        string?[]? before = _headerEdit;
        if (!PlanBaseEdit(header, before, writes, out string?[]? after))
        {
            return;
        }

        Mutate(() => Apply(new HeaderChange(before, after)));
    }

    /// <summary>Replaces the skipped lines with <paramref name="text"/>; null restores the original.</summary>
    public void SetSkippedText(string? text)
    {
        if (text == _skipped)
        {
            return;
        }

        string? before = _skipped;
        Mutate(() => Apply(new SkippedChange(before, text)));
    }

    /// <summary>
    /// True when the document differs from the base: any edit, inserted row, header or skipped-lines edit, or a row sequence other
    /// than the single open base piece from row 0.
    /// </summary>
    public bool IsDirty =>
        _edits.Count > 0
        || _headerEdit is not null
        || _skipped is not null
        || _pieces.Count != 1
        || _pieces[0] is not BasePiece { IsOpen: true, FirstRow: 0 };

    /// <summary>The estimated memory of the overlay and its undo history (see the design: per piece 48, per edited base row 64,
    /// per string 24 + 2 × length, per inserted row 48, per undo step 64), including formula history.</summary>
    public long EstimatedBytes => ConsolidationBytes + _formulaHistoryBytes;

    /// <summary>True when the estimated size of the CSV overlay and its history is above its budget.</summary>
    public bool OverBudget => ConsolidationBytes > _budgetBytes;

    /// <summary>The CSV overlay and its history, which can be consolidated into a new CSV base.</summary>
    private long ConsolidationBytes => 48L * _pieces.Count + _editBytes + _insertedBytes + _historyBytes;

    private string[] FieldsArray(int row)
    {
        RowRef rowRef = Resolve(row);
        if (rowRef is InsertedRow inserted)
        {
            return (string[])inserted.Fields.Clone();
        }

        int baseRow = ((BaseRowRef)rowRef).BaseRow;
        return Merge(_base.Record(baseRow), EditOrNull(baseRow));
    }

    private string?[]? EditOrNull(int baseRow) => _edits.TryGetValue(baseRow, out BaseEdit edit) ? edit.Fields : null;

    /// <summary>The number of fields of a base row or the header: its record's, or the edit's when the edit is longer.</summary>
    private static int FieldCount(CsvRecord record, string?[]? edit) => Math.Max(record.Fields.Length, edit?.Length ?? 0);

    private static string[] Merge(CsvRecord record, string?[]? edit)
    {
        int count = FieldCount(record, edit);
        var fields = new string[count];
        for (int i = 0; i < count; i++)
        {
            if (edit is not null && i < edit.Length && edit[i] is { } value)
            {
                fields[i] = value;
            }
            else
            {
                fields[i] = i < record.Fields.Length ? record.Fields[i] : string.Empty;
            }
        }

        return fields;
    }

    private static string[] EmptyFields(int count)
    {
        var fields = new string[count];
        Array.Fill(fields, string.Empty);
        return fields;
    }

    /// <summary>The width of a new row: the base's largest field count, the header's field count, and at least one.</summary>
    private int NewRowWidth() => Math.Max(1, Math.Max(_base.MaxFieldCount, HeaderFields.Count));

    /// <summary>
    /// Plans the edit of a base record (a row or the header) for the writes. Returns false when nothing changes. Throws when a
    /// write would change a truncated value or the field count of a row with hidden fields.
    /// </summary>
    private static bool PlanBaseEdit(CsvRecord record, string?[]? edit, IReadOnlyList<(int Column, string Value)> writes, out string?[]? after, bool sparseGaps = false)
    {
        int count = FieldCount(record, edit);
        int oldLength = edit?.Length ?? 0;
        var pending = new List<(int Column, string Value)>();
        foreach ((int column, string value) in writes)
        {
            if (column < count)
            {
                string current = edit is not null && column < oldLength && edit[column] is { } edited ? edited : column < record.Fields.Length ? record.Fields[column] : string.Empty;
                if (current == value)
                {
                    continue;
                }

                if (Array.BinarySearch(record.Truncated, column) >= 0)
                {
                    throw new CsvEditException(TruncatedMessage);
                }
            }
            else if (record.HiddenFields > 0)
            {
                throw new CsvEditException(HiddenFieldsMessage);
            }

            pending.Add((column, value));
        }

        if (pending.Count == 0)
        {
            after = edit;
            return false;
        }

        int length = Math.Max(oldLength, pending.Max(p => p.Column) + 1);
        var result = new string?[length];
        for (int i = 0; i < length; i++)
        {
            // Base-row gaps use null internally; header gaps remain explicit empty fields.
            result[i] = i < oldLength ? edit![i] : (i < count || sparseGaps ? null : string.Empty);
        }

        foreach ((int column, string value) in pending)
        {
            string? original = column < record.Fields.Length ? record.Fields[column] : null;
            result[column] = value == original ? null : value;
        }

        after = result.All(v => v is null) && result.Length <= record.Fields.Length ? null : result;
        return true;
    }

    private static bool PlanInsertedFields(string[] current, IReadOnlyList<(int Column, string Value)> writes, out string[] after)
    {
        var pending = writes.Where(w => w.Column >= current.Length || current[w.Column] != w.Value).ToList();
        if (pending.Count == 0)
        {
            after = current;
            return false;
        }

        var result = EmptyFields(Math.Max(current.Length, pending.Max(p => p.Column) + 1));
        Array.Copy(current, result, current.Length);
        foreach ((int column, string value) in pending)
        {
            result[column] = value;
        }

        after = result;
        return true;
    }

    private long[] Starts()
    {
        int baseRows = _base.RowCount;
        if (!_startsValid || _startsBaseRows != baseRows)
        {
            var starts = new long[_pieces.Count + 1];
            for (int i = 0; i < _pieces.Count; i++)
            {
                starts[i + 1] = starts[i] + PieceLength(_pieces[i], baseRows);
            }

            _starts = starts;
            _startsBaseRows = baseRows;
            _startsValid = true;
        }

        return _starts;
    }

    private static long PieceLength(Piece piece, int baseRows) => piece switch
    {
        BasePiece { IsOpen: true } open => baseRows - open.FirstRow,
        BasePiece basePiece => basePiece.Count,
        InsertedPiece inserted => inserted.Rows.Count,
        _ => 0,
    };

    private int PieceLengthNow(Piece piece) => (int)PieceLength(piece, _base.RowCount);

    /// <summary>The index of the first piece starting at or after <paramref name="row"/>.</summary>
    private int LowerBoundRow(long row)
    {
        long[] starts = Starts();
        int lo = 0;
        int hi = starts.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (starts[mid] < row)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    /// <summary>
    /// The index where a new piece starting at document row <paramref name="row"/> goes: the first piece at that row that is not empty
    /// (so after an empty open piece there, and before the piece that starts there).
    /// </summary>
    private int Boundary(long row)
    {
        int index = LowerBoundRow(row);
        while (index < _pieces.Count && PieceLengthNow(_pieces[index]) == 0)
        {
            index++;
        }

        return index;
    }

    private void CheckRow(int row)
    {
        if (row < 0 || row >= RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }
    }

    private void CheckRange(int first, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        if ((long)first + count > RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "The rows are beyond the end of the document.");
        }
    }

    /// <summary>The index of the piece holding document row <paramref name="row"/>, and the offset of the row in it.</summary>
    private void Locate(int row, out int index, out long offset)
    {
        long[] starts = Starts();
        index = LowerBoundRow(row + 1L) - 1;
        offset = row - starts[index];
    }

    /// <summary>Makes a piece boundary at document row <paramref name="row"/>, splitting the piece that holds it.</summary>
    private void SplitAt(int row)
    {
        if (row <= 0 || row >= RowCount)
        {
            return;
        }

        Locate(row, out int index, out long offsetLong);
        if (offsetLong == 0)
        {
            return;
        }

        int offset = (int)offsetLong;
        Piece piece = _pieces[index];
        Piece head;
        Piece tail;
        if (piece is BasePiece basePiece)
        {
            head = new BasePiece(basePiece.FirstRow, offset, false);
            tail = basePiece.IsOpen
                ? new BasePiece(basePiece.FirstRow + offset, 0, true)
                : new BasePiece(basePiece.FirstRow + offset, basePiece.Count - offset, false);
        }
        else
        {
            var inserted = (InsertedPiece)piece;
            head = new InsertedPiece(inserted.Rows.Take(offset).ToArray());
            tail = new InsertedPiece(inserted.Rows.Skip(offset).ToArray());
        }

        Apply(new SpliceChange(index, [piece], [head, tail]));
    }
}
