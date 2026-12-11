namespace Csvedit.Core.Formulas;

/// <summary>Identifies a file column by its zero-based index or a formula column by its session ID.</summary>
/// <param name="IsFormula">True for a formula column.</param>
/// <param name="Index">The file index or formula ID.</param>
public readonly record struct ColumnId(bool IsFormula, int Index)
{
    /// <summary>Identifies a file column.</summary>
    public static ColumnId File(int index) => new(false, index);

    /// <summary>Identifies a formula column.</summary>
    public static ColumnId Formula(int id) => new(true, id);

    /// <summary>Finds a column's position in the view, or returns -1 if it is missing.</summary>
    internal int PositionIn(IReadOnlyList<ColumnId> view)
    {
        for (int position = 0; position < view.Count; position++)
        {
            if (view[position] == this)
            {
                return position;
            }
        }

        return -1;
    }
}
