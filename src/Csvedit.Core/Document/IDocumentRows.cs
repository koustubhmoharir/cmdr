using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// The rows of a document, for reading only: what the grid and search see. Changes go through <see cref="CsvDocument.Edit"/>, which
/// takes the snapshot first and refuses edits while a save runs. UI thread only.
/// </summary>
public interface IDocumentRows
{
    /// <summary>The number of document rows (growing while the index scans).</summary>
    int RowCount { get; }

    /// <summary>The header's fields with its edit applied; empty when the file has no header.</summary>
    IReadOnlyList<string> HeaderFields { get; }

    /// <summary>
    /// The largest number of fields of any row or of the header, with the edits applied: the grid's column count grows with it. It can fall after
    /// an undo.
    /// </summary>
    int MaxFieldCount { get; }

    /// <summary>The fields of a row, its edits applied.</summary>
    /// <param name="row">The document row, zero-based.</param>
    IReadOnlyList<string> Fields(int row);

    /// <summary>The state of a cell: edited, missing, truncated.</summary>
    /// <param name="row">The document row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    CellState Cell(int row, int column);

    /// <summary>Whether a row was inserted (it is not in the file).</summary>
    /// <param name="row">The document row, zero-based.</param>
    bool IsInserted(int row);

    /// <summary>Whether a row is malformed in the file and not edited.</summary>
    /// <param name="row">The document row, zero-based.</param>
    bool IsMalformed(int row);

    /// <summary>Why a row is malformed, or null.</summary>
    /// <param name="row">The document row, zero-based.</param>
    string? MalformedReason(int row);

    /// <summary>The number of fields past the field limit, which are kept but not shown.</summary>
    /// <param name="row">The document row, zero-based.</param>
    int HiddenFields(int row);

    /// <summary>Whether there is a step to undo.</summary>
    bool CanUndo { get; }

    /// <summary>Whether there is a step to redo.</summary>
    bool CanRedo { get; }
}
