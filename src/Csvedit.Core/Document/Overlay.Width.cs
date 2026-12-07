namespace Csvedit.Core.Document;

/// <summary>
/// The widest row of the overlay: the largest number of fields of any row or the header, with the edits applied (the grid's column count).
/// </summary>
public sealed partial class Overlay
{
    // The last value of MaxFieldCount, with the version and the base's counts it was computed for.
    private (long Version, int BaseRows, int BaseFields, int Fields)? _widthCache;

    /// <summary>
    /// The largest number of fields of any row or of the header, with the edits applied. It is the largest of: the base's largest field count
    /// (hidden fields included), the header's count with its edit, the length of an edited base row that is in the sequence (an edit only appends
    /// fields, so an edit's length is the row's count), and the fields of the longest inserted row.
    /// </summary>
    /// <remarks>
    /// Computed when the version or the base's counts change, and kept otherwise. It can fall after an undo, since the rows and the edits that were
    /// wide go away with it; the grid keeps the columns it has until its layout is made again.
    /// </remarks>
    public int MaxFieldCount
    {
        get
        {
            int baseRows = _base.RowCount;
            int baseFields = _base.MaxFieldCount;
            if (_widthCache is { } cached && cached.Version == Version && cached.BaseRows == baseRows && cached.BaseFields == baseFields)
            {
                return cached.Fields;
            }

            IReadOnlyList<Piece> pieces = Pieces;
            (int First, int Count)[] ranges = pieces
                .OfType<BasePiece>()
                .Select(piece => (piece.FirstRow, piece.Count))
                .OrderBy(range => range.FirstRow)
                .ToArray();
            int fields = Math.Max(baseFields, HeaderFields.Count);
            foreach (KeyValuePair<int, string?[]> edit in _edits)
            {
                if (edit.Value.Length > fields && InRanges(edit.Key, ranges))
                {
                    fields = edit.Value.Length;
                }
            }

            foreach (Piece piece in pieces)
            {
                if (piece is InsertedPiece inserted)
                {
                    foreach (InsertedRow row in inserted.Rows)
                    {
                        fields = Math.Max(fields, row.Fields.Length);
                    }
                }
            }

            _widthCache = (Version, baseRows, baseFields, fields);
            return fields;
        }
    }

    // Whether a base row lies in one of the ranges of base rows that are in the sequence (sorted by their first row, and disjoint).
    private static bool InRanges(int baseRow, (int First, int Count)[] ranges)
    {
        int low = 0;
        int high = ranges.Length - 1;
        int found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (ranges[middle].First <= baseRow)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found >= 0 && baseRow < ranges[found].First + ranges[found].Count;
    }
}
