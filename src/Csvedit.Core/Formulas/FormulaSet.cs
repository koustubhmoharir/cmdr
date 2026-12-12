using System.Collections.Immutable;

namespace Csvedit.Core.Formulas;

/// <summary>A session formula column in the formula area.</summary>
/// <param name="Id">The column's formula identity.</param>
/// <param name="Name">The column's displayed name.</param>
/// <param name="Ranges">The populated formula ranges for the column.</param>
public sealed record FormulaColumn(int Id, string Name, FormulaRanges Ranges)
{
    /// <summary>Returns the formula at a zero-based data row, or null for a blank cell.</summary>
    public Formula? FormulaAt(int row) => Ranges.At(row);
}

/// <summary>An immutable set of formula columns in view order.</summary>
public sealed class FormulaSet
{
    // A revision must identify a set even when an edit branches from an older set after undo.
    private static long _lastRevision;

    /// <summary>The empty set at the start of a session.</summary>
    public static FormulaSet Empty { get; } = new([], 0, 0);

    /// <summary>The columns in formula area order.</summary>
    public ImmutableArray<FormulaColumn> Columns { get; }

    /// <summary>The ID that an insertion into this set will use.</summary>
    public int NextId { get; }

    /// <summary>The revision identifying this set, greater than the revision of its predecessor.</summary>
    public long Revision { get; }

    /// <summary>The formula identities in the order used by <see cref="ColumnMap"/>.</summary>
    public ImmutableArray<int> Placements => Columns.Select(column => column.Id).ToImmutableArray();

    /// <summary>The estimated definition bytes, using a fixed column cost and two bytes per name or formula character.</summary>
    internal long EstimatedBytes => Columns.Sum(column => 64 + 2L * column.Name.Length + column.Ranges.Sum(_ => 24L))
        + Columns.SelectMany(column => column.Ranges).Select(range => range.Formula).Distinct<Formula>(ReferenceEqualityComparer.Instance).Sum(formula => 2L * formula.TextLength);

    /// <summary>Creates a set from its ordered definitions, next identity and revision.</summary>
    private FormulaSet(ImmutableArray<FormulaColumn> columns, int nextId, long revision)
    {
        Columns = columns;
        NextId = nextId;
        Revision = revision;
    }

    /// <summary>Inserts empty session columns in a single undoable change.</summary>
    public FormulaSet InsertEmpty(int index, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, Columns.Length);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        int next = checked(NextId + count);
        var added = Enumerable.Range(NextId, count).Select(id => new FormulaColumn(id, string.Empty, FormulaRanges.Empty));
        return NewSet(Columns.InsertRange(index, added), next);
    }

    /// <summary>Seeds a whole-column definition for tests that exercise evaluation on every row.</summary>
    internal FormulaSet Insert(int index, string name, Formula formula) =>
        InsertEmpty(index, 1).Rename(NextId, name).ReplaceFormula(NextId, formula);

    /// <summary>Inserts a column with one populated data row.</summary>
    public FormulaSet Insert(int index, string name, Formula formula, int row) =>
        InsertEmpty(index, 1).Rename(NextId, name).SetRange(NextId, row, row, formula);

    /// <summary>Replaces the bound formula of the column with the given identity.</summary>
    internal FormulaSet ReplaceFormula(int id, Formula formula)
    {
        ArgumentNullException.ThrowIfNull(formula);
        return SetRange(id, 0, FormulaRanges.MaxRow, formula);
    }

    /// <summary>Assigns or clears an inclusive interval of zero-based data rows.</summary>
    public FormulaSet SetRange(int id, int first, int last, Formula? formula)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(last, FormulaRanges.MaxRow);
        ArgumentOutOfRangeException.ThrowIfLessThan(last, first);
        int index = IndexOf(id);
        var column = Columns[index];
        var ranges = column.Ranges.Set(first, last, formula);
        return ReferenceEquals(ranges, column.Ranges) ? this : NewSet(Columns.SetItem(index, column with { Ranges = ranges }), NextId);
    }

    /// <summary>Inserts blank data rows.</summary>
    public FormulaSet InsertRows(int at, int count) => TransformRows(at, count, r => r.InsertRows(at, count));
    /// <summary>Deletes data rows.</summary>
    public FormulaSet DeleteRows(int at, int count) => TransformRows(at, count, r => r.DeleteRows(at, count));
    /// <summary>Moves rows to a destination in the post-removal sequence.</summary>
    public FormulaSet MoveRows(int at, int count, int destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(destination);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(destination, FormulaRanges.MaxRow);
        return TransformRows(at, count, r => r.MoveRows(at, count, destination));
    }
    /// <summary>Copies rows immediately after the selected rows.</summary>
    public FormulaSet DuplicateRows(int at, int count) => TransformRows(at, count, r => r.DuplicateRows(at, count));

    private FormulaSet TransformRows(int at, int count, Func<FormulaRanges, FormulaRanges> transform)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(at, FormulaRanges.MaxRow);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (Columns.IsEmpty) return this;
        bool changed = false;
        var columns = Columns.Select(column =>
        {
            var ranges = transform(column.Ranges);
            changed |= !ReferenceEquals(ranges, column.Ranges);
            return ReferenceEquals(ranges, column.Ranges) ? column : column with { Ranges = ranges };
        }).ToImmutableArray();
        return changed ? NewSet(columns, NextId) : this;
    }

    /// <summary>Renames the column with the given identity.</summary>
    public FormulaSet Rename(int id, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        int index = IndexOf(id);
        FormulaColumn column = Columns[index];
        return column.Name == name ? this : NewSet(Columns.SetItem(index, column with { Name = name }), NextId);
    }

    /// <summary>Moves file references with their columns after a file-column insertion.</summary>
    public FormulaSet AfterInsertFileColumns(int at, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (Columns.IsEmpty) return this;

        ColumnId? Map(ColumnId id) => id.IsFormula || id.Index < at ? id : ColumnId.File(checked(id.Index + count));

        var cache = new Dictionary<Formula, Formula>(ReferenceEqualityComparer.Instance);
        var columns = Columns.Select(column =>
        {
            var ranges = column.Ranges.Rewrite(Map, cache);
            return ReferenceEquals(ranges, column.Ranges) ? column : column with { Ranges = ranges };
        }).ToImmutableArray();
        return columns.SequenceEqual(Columns) ? this : NewSet(columns, NextId);
    }

    /// <summary>
    /// Removes the selected formulas and breaks references to deleted columns. File indices must be ascending and distinct.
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

        var cache = new Dictionary<Formula, Formula>(ReferenceEqualityComparer.Instance);
        var columns = Columns.Where(column => !removed.Contains(column.Id)).Select(column =>
        {
            var ranges = column.Ranges.Rewrite(Map, cache);
            return ReferenceEquals(ranges, column.Ranges) ? column : column with { Ranges = ranges };
        }).ToImmutableArray();
        return columns.SequenceEqual(Columns) ? this : NewSet(columns, NextId);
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
