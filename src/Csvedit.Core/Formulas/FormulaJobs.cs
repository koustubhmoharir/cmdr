using Csvedit.Core.Document;

namespace Csvedit.Core.Formulas;

/// <summary>The background calculation of full-mode formula columns.</summary>
internal static class FormulaJobs
{
    internal static readonly int BytesPerValue = System.Runtime.CompilerServices.Unsafe.SizeOf<FormulaValue>();

    /// <summary>The result of a full-mode job, including its cell-read count.</summary>
    /// <param name="State">The final state available for publication.</param>
    /// <param name="CellReads">The number of cell reads performed.</param>
    /// <param name="Values">The complete result columns by ID, when ready.</param>
    /// <param name="Message">A message for a failed or limited calculation.</param>
    internal sealed record Outcome(FormulaEngineState State, long CellReads, Dictionary<int, FormulaValue[]>? Values = null, string? Message = null);

    /// <summary>Evaluates a snapshot with a complete index, in view-column order and then in row order.</summary>
    /// <exception cref="OperationCanceledException">The job was cancelled.</exception>
    internal static Outcome Evaluate(DocumentSnapshot snapshot, ColumnMap map, DocumentOptions options, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        int rowCount = snapshot.RowCount;
        var formulas = snapshot.Formulas.Columns.ToDictionary(column => column.Id);
        if (map.Count - map.FileColumnCount != formulas.Count ||
            snapshot.Formulas.Columns.Any(column => map.ViewOf(ColumnId.Formula(column.Id)) < 0))
        {
            return new(FormulaEngineState.Failed, 0, Message: "The formula columns do not match the view.");
        }

        long values = (long)rowCount * formulas.Count;
        if (values > options.FormulaResultBudgetBytes / BytesPerValue || rowCount > Array.MaxLength)
        {
            return BudgetExceeded(0);
        }

        long textBytesLeft = options.FormulaResultBudgetBytes - values * BytesPerValue;
        var results = new Dictionary<int, FormulaValue[]>();
        SnapshotCells? cells = null;
        try
        {
            using SnapshotReader reader = snapshot.OpenReader();
            cells = new SnapshotCells(snapshot, reader, map, options.FormulaWorkLimit,
                (column, row) => results.TryGetValue(column, out FormulaValue[]? values)
                    ? values[row] : FormulaValue.ReferenceError);
            var workspace = new FormulaEvaluator.Workspace(cacheInvariantRanges: true);
            foreach (ColumnId column in map.View)
            {
                if (!column.IsFormula) continue;

                cancellation.ThrowIfCancellationRequested();
                var columnValues = new FormulaValue[rowCount];
                results.Add(column.Index, columnValues);
                FormulaColumn definition = formulas[column.Index];
                for (int row = 0; row < rowCount; row++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Formula? formula = definition.FormulaAt(row);
                    FormulaValue value = formula is null ? FormulaValue.Blank : workspace.Evaluate(formula, row + 1, cells, cancellation);
                    if (value.Kind == FormulaValueKind.Text)
                    {
                        textBytesLeft -= 2L * value.ToText().Length;
                        if (textBytesLeft < 0) return BudgetExceeded(cells.CellReads);
                    }

                    columnValues[row] = value;
                }
            }

            return new(FormulaEngineState.Ready, cells.CellReads, results);
        }
        catch (WorkLimitException exception)
        {
            return new(FormulaEngineState.TooCostly, cells!.CellReads, Message: exception.Message);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or UnauthorizedAccessException)
        {
            return new(FormulaEngineState.Failed, cells?.CellReads ?? 0, Message: exception.Message);
        }
    }

    /// <summary>Reports a job whose estimated results exceed its memory limit.</summary>
    private static Outcome BudgetExceeded(long reads) =>
        new(FormulaEngineState.OverBudget, reads, Message: "Formula results exceed the memory budget");

    /// <summary>Stops evaluation before a cell read would exceed the job's limit.</summary>
    internal sealed class WorkLimitException() : Exception("Formula too costly for this file");

    /// <summary>Reads the job's snapshot and formula values through the current view.</summary>
    internal sealed class SnapshotCells(
        DocumentSnapshot snapshot, SnapshotReader reader, ColumnMap map,
        long workLimit, Func<int, int, FormulaValue> formulaCell, Action<ColumnId, int>? onRead = null, DateTimeOffset? now = null) : IFormulaCells
    {
        private readonly Dictionary<ColumnId, FormulaColumnType> _types = [];
        public DateTimeOffset Now { get; } = now ?? DateTimeOffset.Now;

        public CsvColumnType ColumnType(ColumnId column) => Classification(column).Type;

        private FormulaColumnType Classification(ColumnId column)
        {
            var assigned = map.TypeOf(column);
            if (assigned.Type != CsvColumnType.Auto) return assigned;
            if (_types.TryGetValue(column, out var known)) return known;
            int count = Math.Min(100, RowCount);
            if (column.IsFormula)
                return _types[column] = FormulaColumnType.InferResults(Enumerable.Range(0, count).Select(i => formulaCell(column.Index, i)));

            // Core callers without a grid use the same sample as the UI.
            string[] sample = new string[count];
            for (int i = 0; i < count; i++)
            {
                ReplaceRow record = snapshot.RowForReplace(i, reader);
                sample[i] = column.Index < record.Fields.Count && !record.Truncated.Contains(column.Index)
                    ? record.Fields[column.Index] : "";
            }
            return _types[column] = FormulaColumnType.Infer(sample);
        }

        private int _cachedRow;
        private ReplaceRow? _cachedRecord;

        /// <summary>The count of cell reads, including references to already evaluated formula values.</summary>
        internal long CellReads { get; private set; }

        /// <inheritdoc />
        public IReadOnlyList<ColumnId> View => map.View;

        /// <inheritdoc />
        public int RowCount => snapshot.RowCount;

        /// <inheritdoc />
        public int PositionOf(ColumnId column) => map.ViewOf(column);

        /// <inheritdoc />
        public FormulaValue Cell(ColumnId column, int row) => Read(column, row, raw: false);

        public FormulaValue Raw(ColumnId column, int row) => Read(column, row, raw: true);

        private FormulaValue Read(ColumnId column, int row, bool raw)
        {
            if (CellReads == workLimit) throw new WorkLimitException();
            CellReads++;
            onRead?.Invoke(column, row - 1);

            if (column.IsFormula)
            {
                return formulaCell(column.Index, row - 1);
            }

            if (_cachedRow != row)
            {
                _cachedRecord = snapshot.RowForReplace(row - 1, reader);
                _cachedRow = row;
            }

            ReplaceRow record = _cachedRecord!;
            int index = column.Index;
            if (record.Truncated.Contains(index)) return FormulaValue.ValueError;

            return index < record.Fields.Count && record.Fields[index].Length != 0
                ? raw ? FormulaValue.FromText(record.Fields[index]) : Classification(column).Parse(record.Fields[index])
                : FormulaValue.Blank;
        }
    }
}
