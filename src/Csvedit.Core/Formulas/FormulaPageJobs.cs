using System.Diagnostics;
using Csvedit.Core.Document;

namespace Csvedit.Core.Formulas;

/// <summary>Evaluates live columns over bounded windows of a snapshot.</summary>
internal static class FormulaPageJobs
{
    /// <summary>The number of document rows in a formula page.</summary>
    internal const int PageSize = 256;

    /// <summary>The requested rows of a page, with their values and estimated storage cost.</summary>
    internal sealed record Page(int FirstRow, Dictionary<int, FormulaValue[]> Values, long Bytes)
    {
        /// <summary>Reads a column result at a zero-based document row in the page.</summary>
        internal FormulaValue Cell(int id, int row) => Values[id][row - FirstRow];
    }

    /// <summary>Reports that a page's working results cannot fit the memory budget.</summary>
    internal sealed class BudgetExceededException() : Exception("Formula page exceeds the memory budget");

    /// <summary>Evaluates the requested rows and live columns of a page, including all their live dependencies.</summary>
    internal static Page Evaluate(DocumentSnapshot snapshot, ColumnMap map, Dictionary<int, FormulaRules.Rule> rules,
        int firstRow, int lastRow, IReadOnlyCollection<int> columns, DocumentOptions options, CancellationToken cancellation,
        Action<ColumnId, int>? onRead = null, Func<int, int, FormulaValue>? readStored = null, DateTimeOffset? now = null)
    {
        cancellation.ThrowIfCancellationRequested();
        var needed = new Dictionary<int, RowRanges>();
        long bytesLeft = options.FormulaResultBudgetBytes;
        foreach (int id in columns)
        {
            AddRows(id, firstRow, lastRow);
        }

        // Keep disjoint intervals so a fixed row cannot turn a page job into a scan between distant rows.
        for (int position = map.Count - 1; position >= 0; position--)
        {
            ColumnId column = map[position];
            if (!column.IsFormula || !needed.TryGetValue(column.Index, out RowRanges? ranges)) continue;

            foreach (FormulaRules.RowWindow window in rules[column.Index].Windows)
            {
                cancellation.ThrowIfCancellationRequested();
                ColumnId target = window.Column;
                if (!target.IsFormula || !rules.TryGetValue(target.Index, out FormulaRules.Rule? rule) || !rule.Live)
                    continue;

                foreach (RowRange range in ranges.Items)
                {
                    int first = Math.Max(range.First, window.AppliesFirst);
                    int last = Math.Min(range.Last, window.AppliesLast);
                    if (first > last) continue;
                    if (window.Absolute) AddRows(target.Index, window.First - 1, window.Last - 1);
                    else AddRows(target.Index, first + window.First, last + window.Last);
                }
            }
        }

        using SnapshotReader reader = snapshot.OpenReader();
        var evaluated = new Dictionary<int, FormulaValue[][]>();
        var cells = new FormulaJobs.SnapshotCells(snapshot, reader, map, options.FormulaWorkLimit, ReadFormula, onRead, now);
        var workspace = new FormulaEvaluator.Workspace(cacheInvariantRanges: false);
        foreach (ColumnId column in map.View)
        {
            if (!column.IsFormula || !needed.TryGetValue(column.Index, out RowRanges? ranges)) continue;

            var segments = new FormulaValue[ranges.Items.Count][];
            for (int index = 0; index < segments.Length; index++)
            {
                RowRange range = ranges.Items[index];
                var values = new FormulaValue[range.Count];
                segments[index] = values;
                for (int offset = 0; offset < values.Length; offset++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int row = range.First + offset;
                    Formula? formula = rules[column.Index].Definition.FormulaAt(row);
                    FormulaValue value = formula is null ? FormulaValue.Blank : workspace.Evaluate(formula, row + 1,
                        cells, cancellation);
                    if (value.Kind == FormulaValueKind.Text) Charge(2L * value.ToText().Length);
                    values[offset] = value;
                }
            }

            evaluated.Add(column.Index, segments);
        }

        int length = lastRow - firstRow + 1;
        long pageBytes = 0;
        var result = new Dictionary<int, FormulaValue[]>();
        foreach (int id in columns)
        {
            int index = needed[id].Find(firstRow);
            RowRange range = needed[id].Items[index];
            FormulaValue[] segment = evaluated[id][index];
            int offset = firstRow - range.First;
            FormulaValue[] values = offset == 0 && segment.Length == length ? segment : segment.AsSpan(offset, length).ToArray();
            result.Add(id, values);
            pageBytes += (long)values.Length * FormulaJobs.BytesPerValue;
            foreach (FormulaValue value in values)
            {
                if (value.Kind == FormulaValueKind.Text) pageBytes += 2L * value.ToText().Length;
            }
        }

        return new(firstRow, result, pageBytes);

        // All planned rows are clipped to the document before contributing to the working-set estimate.
        void AddRows(int id, long first, long last)
        {
            first = Math.Max(0, first);
            last = Math.Min(snapshot.RowCount - 1L, last);
            if (first > last) return;
            if (!needed.TryGetValue(id, out RowRanges? ranges)) needed.Add(id, ranges = new());
            Charge(ranges.Add(new((int)first, (int)last)) * FormulaJobs.BytesPerValue);
        }

        void Charge(long bytes)
        {
            bytesLeft -= bytes;
            if (bytesLeft < 0) throw new BudgetExceededException();
        }

        FormulaValue ReadFormula(int id, int row)
        {
            if (!rules.TryGetValue(id, out FormulaRules.Rule? rule)) return FormulaValue.ReferenceError;
            if (!rule.Live) return readStored?.Invoke(id, row) ?? FormulaValue.Unavailable;

            int segment = needed.TryGetValue(id, out RowRanges? ranges) ? ranges.Find(row) : -1;
            Debug.Assert(segment >= 0 && evaluated.ContainsKey(id), "A live read was not planned and evaluated.");
            if (segment < 0 || !evaluated.TryGetValue(id, out FormulaValue[][]? values))
                throw new InvalidOperationException("A live read was not planned and evaluated.");
            return values[segment][row - ranges!.Items[segment].First];
        }
    }

    /// <summary>A closed, zero-based row interval.</summary>
    private readonly record struct RowRange(int First, int Last)
    {
        /// <summary>The number of rows in the interval.</summary>
        internal int Count => Last - First + 1;
    }

    /// <summary>Maintains sorted intervals, merging overlap and adjacency.</summary>
    private sealed class RowRanges
    {
        /// <summary>The disjoint intervals in ascending row order.</summary>
        internal List<RowRange> Items { get; } = [];

        /// <summary>Adds an interval and returns the number of newly covered rows.</summary>
        internal long Add(RowRange range)
        {
            int index = FirstEndingAtOrAfter(range.First - 1);
            int end = index;
            long existing = 0;
            while (end < Items.Count && Items[end].First <= range.Last + 1)
            {
                RowRange item = Items[end++];
                existing += item.Count;
                range = new(Math.Min(range.First, item.First), Math.Max(range.Last, item.Last));
            }

            Items.RemoveRange(index, end - index);
            Items.Insert(index, range);
            return range.Count - existing;
        }

        /// <summary>Finds the interval covering the row, or returns -1.</summary>
        internal int Find(int row)
        {
            int index = FirstEndingAtOrAfter(row);
            return index < Items.Count && Items[index].First <= row ? index : -1;
        }

        /// <summary>Finds the first interval whose end is at least the given row.</summary>
        private int FirstEndingAtOrAfter(int row)
        {
            int lo = 0;
            int hi = Items.Count;
            while (lo < hi)
            {
                int middle = lo + (hi - lo) / 2;
                if (Items[middle].Last < row) lo = middle + 1;
                else hi = middle;
            }

            return lo;
        }
    }
}
