namespace Csvedit.Core.Formulas;

/// <summary>Maps the columns of a view to the file and formula columns that it shows.</summary>
public sealed class ColumnMap
{
    private readonly Dictionary<ColumnId, int> _positions = [];
    private readonly int[] _gaps;

    /// <summary>Places the formulas in their gaps, keeping the given order within each gap.</summary>
    /// <param name="fileColumnCount">The number of file columns.</param>
    /// <param name="formulaPlacements">
    /// The formula IDs and the file columns they follow. A gap of -1 is before the first file column. A gap beyond the last file
    /// column is clamped to the last one (or to -1 if there are no file columns), for example after an undo shrinks the file.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="formulaPlacements"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The file column count is negative or a gap is less than -1.</exception>
    /// <exception cref="ArgumentException">A formula ID occurs more than once.</exception>
    public ColumnMap(int fileColumnCount, IReadOnlyList<(int FormulaId, int Gap)> formulaPlacements)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fileColumnCount);
        ArgumentNullException.ThrowIfNull(formulaPlacements);
        FileColumnCount = fileColumnCount;

        var formulasByGap = new Dictionary<int, List<int>>();
        foreach ((int formulaId, int gap) in formulaPlacements)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(gap, -1);
            int clampedGap = Math.Min(gap, fileColumnCount - 1);
            if (!formulasByGap.TryGetValue(clampedGap, out List<int>? formulas))
            {
                formulas = [];
                formulasByGap.Add(clampedGap, formulas);
            }

            formulas.Add(formulaId);
        }

        var view = new ColumnId[checked(fileColumnCount + formulaPlacements.Count)];
        _gaps = new int[view.Length];
        int position = 0;
        for (int gap = -1; gap < fileColumnCount; gap++)
        {
            if (gap >= 0)
            {
                Add(ColumnId.File(gap), gap);
            }

            if (formulasByGap.TryGetValue(gap, out List<int>? formulas))
            {
                foreach (int formulaId in formulas)
                {
                    Add(ColumnId.Formula(formulaId), gap);
                }
            }
        }

        View = Array.AsReadOnly(view);

        void Add(ColumnId column, int gap)
        {
            if (!_positions.TryAdd(column, position))
            {
                throw new ArgumentException($"Formula ID {column.Index} occurs more than once.", nameof(formulaPlacements));
            }

            view[position] = column;
            _gaps[position] = gap;
            position++;
        }
    }

    /// <summary>Gets the number of columns in the view.</summary>
    public int Count => View.Count;

    /// <summary>Gets the number of file columns.</summary>
    public int FileColumnCount { get; }

    /// <summary>Gets the column identities in view order.</summary>
    public IReadOnlyList<ColumnId> View { get; }

    /// <summary>Gets the identity of the column at the given view index.</summary>
    public ColumnId this[int view] => View[view];

    /// <summary>Gets the view index of the given column, or -1 if it is absent.</summary>
    public int ViewOf(ColumnId column) => _positions.GetValueOrDefault(column, -1);

    /// <summary>Gets the file index of the given view column, or null for a formula column.</summary>
    public int? FileColumn(int view) => this[view] is { IsFormula: false } column ? column.Index : null;

    /// <summary>Gets the view index of the given file column, or -1 if it is absent.</summary>
    public int ViewOfFile(int fileColumn) => ViewOf(ColumnId.File(fileColumn));

    /// <summary>Gets the gap of a formula column or the file index of a file column at the given view index.</summary>
    public int GapOf(int view) => _gaps[view];

    /// <summary>Gets the distinct file columns of the given view columns, sorted by file index.</summary>
    public IReadOnlyList<int> FileColumns(IEnumerable<int> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        var columns = new SortedSet<int>();
        foreach (int view in views)
        {
            if (FileColumn(view) is { } column)
            {
                columns.Add(column);
            }
        }

        return columns.ToArray();
    }

    /// <summary>Gets whether the view contains any formula columns.</summary>
    public bool HasFormulas => Count > FileColumnCount;

    /// <summary>Creates a map with only file columns, in file order.</summary>
    public static ColumnMap Identity(int fileColumnCount) => new(fileColumnCount, []);
}
