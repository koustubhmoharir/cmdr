namespace Csvedit.Core.Document;

/// <summary>
/// The identity of a document row. It is stable across moves, deletes and undo, unlike a row number.
/// </summary>
public abstract class RowRef
{
}

/// <summary>A row of the base, by its index in the base. Equal when the base rows are equal.</summary>
public sealed class BaseRowRef(int baseRow) : RowRef, IEquatable<BaseRowRef>
{
    /// <summary>The index of the row in the base.</summary>
    public int BaseRow { get; } = baseRow;

    public bool Equals(BaseRowRef? other) => other is not null && other.BaseRow == BaseRow;

    public override bool Equals(object? obj) => Equals(obj as BaseRowRef);

    public override int GetHashCode() => BaseRow;

    public override string ToString() => $"BaseRowRef {{ BaseRow = {BaseRow} }}";
}

/// <summary>
/// A row added by the overlay. Its identity is its reference. <see cref="Fields"/> is replaced as a whole by the overlay
/// (never changed in place) and is read-only to everyone else.
/// </summary>
public sealed class InsertedRow : RowRef
{
    internal InsertedRow(string[] fields)
    {
        Fields = fields;
    }

    /// <summary>The field values of the row.</summary>
    public string[] Fields { get; internal set; }
}
