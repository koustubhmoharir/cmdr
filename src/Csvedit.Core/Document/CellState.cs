namespace Csvedit.Core.Document;

/// <summary>What a cell of the document shows beyond its value.</summary>
[Flags]
public enum CellState
{
    /// <summary>A plain cell of the base, unchanged.</summary>
    None = 0,

    /// <summary>The cell was set by an edit, or its row was inserted.</summary>
    Edited = 1,

    /// <summary>The column is past the row's field count.</summary>
    Missing = 2,

    /// <summary>The value was cut at the reading limit and cannot be edited.</summary>
    Truncated = 4,
}
