namespace Csvedit.Core.Document;

/// <summary>
/// An immutable copy of an overlay's state for work on another thread (the save): the pieces in document order, the edits of
/// base rows that are in the sequence, the header edit and the skipped-lines text. Taken by <see cref="Overlay.Capture"/> on the
/// UI thread; it shares no mutable state with the overlay. The arrays it holds are not to be changed.
/// </summary>
public sealed class OverlayCapture
{
    internal OverlayCapture(IReadOnlyList<Piece> pieces, IReadOnlyDictionary<int, string?[]> edits, string?[]? headerEdit, string? skippedText)
    {
        Pieces = pieces;
        Edits = edits;
        HeaderEdit = headerEdit;
        SkippedText = skippedText;
    }

    /// <summary>
    /// The pieces in document order. A base piece's Count is the rows it held at capture; the open piece (IsOpen) runs to the end
    /// of the base. Inserted pieces hold copies of their rows.
    /// </summary>
    public IReadOnlyList<Piece> Pieces { get; }

    /// <summary>The edits of base rows that are in the sequence, by base row (null entries are the original fields).</summary>
    public IReadOnlyDictionary<int, string?[]> Edits { get; }

    /// <summary>The header edit (null entries are the original fields), or null when the header is unchanged.</summary>
    public string?[]? HeaderEdit { get; }

    /// <summary>The replacement text of the skipped lines, or null when they are unchanged.</summary>
    public string? SkippedText { get; }
}
