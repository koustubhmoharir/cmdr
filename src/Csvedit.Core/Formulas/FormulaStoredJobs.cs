using Csvedit.Core.Document;

namespace Csvedit.Core.Formulas;

/// <summary>Evaluates requested stored columns and their live dependencies over one complete snapshot.</summary>
internal static class FormulaStoredJobs
{
    /// <summary>Returns the complete set of sealed result columns, disposing intermediates and incomplete results.</summary>
    internal static Dictionary<int, FormulaColumnStore> Evaluate(DocumentSnapshot snapshot, ColumnMap map,
        Dictionary<int, FormulaRules.Rule> rules, HashSet<int> requested, Func<int, int, FormulaValue> readStored,
        long memoryLeft, Func<long, FormulaColumnStore> createStore, long workLimit, Action<long, long> progress,
        CancellationToken cancellation, DateTimeOffset? now = null)
    {
        var needed = new HashSet<int>(requested);
        for (int at = map.Count - 1; at >= 0; at--)
        {
            cancellation.ThrowIfCancellationRequested();
            ColumnId column = map[at];
            if (!column.IsFormula || !needed.Contains(column.Index)) continue;
            foreach (int dependency in FormulaRules.FormulaDependencies(rules[column.Index].Definition, map))
            {
                cancellation.ThrowIfCancellationRequested();
                if (rules[dependency].Live) needed.Add(dependency);
            }
        }

        var evaluated = new Dictionary<int, FormulaColumnStore>();
        try
        {
            using SnapshotReader reader = snapshot.OpenReader();
            var cells = new FormulaJobs.SnapshotCells(snapshot, reader, map, workLimit,
                (id, row) => evaluated.TryGetValue(id, out FormulaColumnStore? store) ? store.Read(row) : readStored(id, row), now: now);
            var workspace = new FormulaEvaluator.Workspace(cacheInvariantRanges: true);
            long total = (long)snapshot.RowCount * needed.Count;
            long done = 0;
            long interval = Math.Max(1, total / 100);
            progress(done, total);
            foreach (ColumnId column in map.View)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!column.IsFormula || !needed.Contains(column.Index)) continue;
                FormulaColumnStore store = createStore(memoryLeft);
                evaluated.Add(column.Index, store);
                FormulaColumn definition = rules[column.Index].Definition;
                for (int row = 0; row < snapshot.RowCount; row++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    Formula? formula = definition.FormulaAt(row);
                    store.Append(formula is null ? FormulaValue.Blank : workspace.Evaluate(formula, row + 1, cells, cancellation));
                    done++;
                    if (done == total || done % interval == 0) progress(done, total);
                }
                store.Seal();
                memoryLeft -= store.MemoryBytes;
            }

            cancellation.ThrowIfCancellationRequested();
            var result = new Dictionary<int, FormulaColumnStore>(requested.Count);
            foreach (int id in requested) result.Add(id, evaluated[id]);
            foreach (int id in requested) evaluated.Remove(id);
            return result;
        }
        finally
        {
            foreach (FormulaColumnStore store in evaluated.Values) store.Dispose();
        }
    }
}
