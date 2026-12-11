using System.Collections.Immutable;

namespace Csvedit.Core.Formulas;

/// <summary>A session formula column and its position among the file columns.</summary>
/// <param name="Id">The column's formula identity.</param>
/// <param name="Name">The column's displayed name.</param>
/// <param name="Formula">The bound formula for the column.</param>
/// <param name="Gap">The file column it follows, or -1 before the first file column.</param>
public sealed record FormulaColumn(int Id, string Name, Formula Formula, int Gap);

/// <summary>An immutable set of formula columns in view order.</summary>
public sealed class FormulaSet
{
    // A revision must identify a set even when an edit branches from an older set after undo.
    private static long _lastRevision;

    /// <summary>The empty set at the start of a session.</summary>
    public static FormulaSet Empty { get; } = new([], 0, 0);

    /// <summary>The columns ordered by gap, then by position within the gap.</summary>
    public ImmutableArray<FormulaColumn> Columns { get; }

    /// <summary>The ID that an insertion into this set will use.</summary>
    public int NextId { get; }

    /// <summary>The revision identifying this set, greater than the revision of its predecessor.</summary>
    public long Revision { get; }

    /// <summary>The formula identities and gaps in the order used by <see cref="ColumnMap"/>.</summary>
    public ImmutableArray<(int FormulaId, int Gap)> Placements => Columns.Select(column => (column.Id, column.Gap)).ToImmutableArray();

    /// <summary>The estimated definition bytes, using a fixed column cost and two bytes per name or formula character.</summary>
    internal long EstimatedBytes => Columns.Sum(column => 64 + 2L * column.Name.Length + 2L * column.Formula.TextLength);

    /// <summary>Creates a set from its ordered definitions, next identity and revision.</summary>
    private FormulaSet(ImmutableArray<FormulaColumn> columns, int nextId, long revision)
    {
        Columns = columns;
        NextId = nextId;
        Revision = revision;
    }

    /// <summary>Inserts a formula column at a zero-based position within its gap.</summary>
    public FormulaSet Insert(int gap, int index, string name, Formula formula)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(gap, -1);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(formula);

        int start = 0;
        while (start < Columns.Length && Columns[start].Gap < gap) start++;
        int end = start;
        while (end < Columns.Length && Columns[end].Gap == gap) end++;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, end - start);

        return NewSet(Columns.Insert(start + index, new FormulaColumn(NextId, name, formula, gap)), checked(NextId + 1));
    }

    /// <summary>Replaces the bound formula of the column with the given identity.</summary>
    public FormulaSet ReplaceFormula(int id, Formula formula)
    {
        ArgumentNullException.ThrowIfNull(formula);
        int index = IndexOf(id);
        FormulaColumn column = Columns[index];
        return column.Formula == formula ? this : NewSet(Columns.SetItem(index, column with { Formula = formula }), NextId);
    }

    /// <summary>Renames the column with the given identity.</summary>
    public FormulaSet Rename(int id, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        int index = IndexOf(id);
        FormulaColumn column = Columns[index];
        return column.Name == name ? this : NewSet(Columns.SetItem(index, column with { Name = name }), NextId);
    }

    /// <summary>Moves file references and gaps with their columns after a file-column insertion.</summary>
    public FormulaSet AfterInsertFileColumns(int at, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (Columns.IsEmpty) return this;

        ColumnId? Map(ColumnId id) => id.IsFormula || id.Index < at ? id : ColumnId.File(checked(id.Index + count));

        return NewSet(Columns.Select(column => column with
        {
            Gap = column.Gap < at ? column.Gap : checked(column.Gap + count),
            Formula = FormulaRewriter.Rewrite(column.Formula, Map),
        }).ToImmutableArray(), NextId);
    }

    /// <summary>
    /// Removes the selected formulas and breaks references to deleted columns. File indices must be ascending and distinct.
    /// Each deleted gap joins the nearest surviving gap to its left, with the columns kept in their original order.
    /// </summary>
    public FormulaSet AfterDeleteFileColumns(IReadOnlyList<int> sortedDistinctColumns, IReadOnlyCollection<int>? removedFormulaIds = null)
    {
        ArgumentNullException.ThrowIfNull(sortedDistinctColumns);
        if (Columns.IsEmpty) return this;

        HashSet<int> removed = removedFormulaIds is null ? [] : new(removedFormulaIds);
        if (sortedDistinctColumns.Count == 0 && !Columns.Any(column => removed.Contains(column.Id))) return this;

        ColumnId? Map(ColumnId id)
        {
            if (id.IsFormula) return removed.Contains(id.Index) ? null : id;
            int index = FindColumn(sortedDistinctColumns, id.Index);
            return index >= 0 ? null : ColumnId.File(id.Index - ~index);
        }

        int MapGap(int gap)
        {
            int index = FindColumn(sortedDistinctColumns, gap);
            // For a deleted gap, the position where its file column would have landed follows the surviving gap.
            return index >= 0 ? gap - index - 1 : gap - ~index;
        }

        return NewSet(Columns.Where(column => !removed.Contains(column.Id)).Select(column => column with
        {
            Gap = MapGap(column.Gap),
            Formula = FormulaRewriter.Rewrite(column.Formula, Map),
        }).ToImmutableArray(), NextId);
    }

    /// <summary>Removes formula columns and breaks references to them.</summary>
    public FormulaSet WithoutFormulas(IReadOnlyCollection<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        return AfterDeleteFileColumns([], ids);
    }

    /// <summary>Finds the index of an existing formula identity.</summary>
    private int IndexOf(int id)
    {
        for (int index = 0; index < Columns.Length; index++)
        {
            if (Columns[index].Id == id) return index;
        }

        throw new ArgumentOutOfRangeException(nameof(id));
    }

    /// <summary>Finds the deleted column, or returns the complement of its insertion position.</summary>
    private static int FindColumn(IReadOnlyList<int> columns, int column)
    {
        int low = 0;
        int high = columns.Count - 1;
        while (low <= high)
        {
            int middle = low + (high - low) / 2;
            int candidate = columns[middle];
            if (candidate == column) return middle;
            if (candidate < column) low = middle + 1;
            else high = middle - 1;
        }

        return ~low;
    }

    /// <summary>Assigns a fresh revision to a changed set.</summary>
    private static FormulaSet NewSet(ImmutableArray<FormulaColumn> columns, int nextId) =>
        new(columns, nextId, Interlocked.Increment(ref _lastRevision));
}
