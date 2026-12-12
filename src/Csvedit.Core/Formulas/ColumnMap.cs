namespace Csvedit.Core.Formulas;

/// <summary>Maps the columns of a view to the file and formula columns that it shows.</summary>
public sealed class ColumnMap
{
    private readonly Dictionary<ColumnId, int> _positions = [];
    private readonly IReadOnlyDictionary<ColumnId, FormulaColumnType> _types;

    /// <summary>File classifications and explicit formula overrides captured for background readers.</summary>
    public FormulaColumnType TypeOf(ColumnId column) => _types.GetValueOrDefault(column);

    /// <summary>Creates a new calculation identity only when the effective types change.</summary>
    public ColumnMap WithTypes(IReadOnlyDictionary<ColumnId, FormulaColumnType> types)
    {
        if (types.Count == _types.Count && types.All(p => TypeOf(p.Key) == p.Value)) return this;
        return new ColumnMap(this, types);
    }

    private ColumnMap(ColumnMap source, IReadOnlyDictionary<ColumnId, FormulaColumnType> types)
    {
        FileColumnCount = source.FileColumnCount;
        _positions = source._positions;
        View = source.View;
        _types = new Dictionary<ColumnId, FormulaColumnType>(types);
    }


    /// <summary>Places all file columns first, followed by the session's ordered formula identities.</summary>
    public ColumnMap(int fileColumnCount, IReadOnlyList<int> formulaIds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fileColumnCount);
        ArgumentNullException.ThrowIfNull(formulaIds);
        FileColumnCount = fileColumnCount;
        _types = new Dictionary<ColumnId, FormulaColumnType>();
        var view = new ColumnId[checked(fileColumnCount + formulaIds.Count)];
        for (int i = 0; i < view.Length; i++)
        {
            var id = i < fileColumnCount ? ColumnId.File(i) : ColumnId.Formula(formulaIds[i - fileColumnCount]);
            if (!_positions.TryAdd(id, i))
                throw new ArgumentException($"Formula ID {id.Index} occurs more than once.", nameof(formulaIds));
            view[i] = id;
        }
        View = Array.AsReadOnly(view);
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
