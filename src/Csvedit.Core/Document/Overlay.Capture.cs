using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

public sealed partial class Overlay
{
    /// <summary>
    /// A copy of the overlay's state for the save (see <see cref="OverlayCapture"/>). The open piece's count is the base rows indexed
    /// now; inserted rows and edited fields are copied, so later edits do not change the capture. Memory is the overlay's own, bounded
    /// by its budget. UI thread only.
    /// </summary>
    public OverlayCapture Capture()
    {
        int baseRows = _base.RowCount;
        var pieces = new Piece[_pieces.Count];
        for (int i = 0; i < _pieces.Count; i++)
        {
            pieces[i] = _pieces[i] switch
            {
                BasePiece { IsOpen: true } open => new BasePiece(open.FirstRow, baseRows - open.FirstRow, true),
                BasePiece basePiece => basePiece,
                InsertedPiece inserted => new InsertedPiece(
                    inserted.Rows.Select(row => new InsertedRow((string[])row.Fields.Clone())).ToArray()),
                _ => throw new InvalidOperationException("Unknown piece."),
            };
        }

        // The base rows of the sequence, as sorted ranges: an edit of a row that is not in the sequence is not copied.
        var ranges = pieces
            .OfType<BasePiece>()
            .Select(piece => (FirstRow: piece.FirstRow, End: piece.IsOpen ? long.MaxValue : piece.FirstRow + (long)piece.Count))
            .Where(range => range.End > range.FirstRow)
            .OrderBy(range => range.FirstRow)
            .ToArray();
        var edits = new Dictionary<int, string?[]>();
        foreach ((int row, string?[] fields) in _edits)
        {
            if (InRanges(ranges, row))
            {
                edits[row] = (string?[])fields.Clone();
            }
        }

        return new OverlayCapture(pieces, edits, _headerEdit is null ? null : (string?[])_headerEdit.Clone(), _skipped);
    }

    /// <summary>Whether a row is in one of the ranges, which are sorted and disjoint.</summary>
    private static bool InRanges((int FirstRow, long End)[] ranges, int row)
    {
        int lo = 0;
        int hi = ranges.Length - 1;
        int found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (ranges[mid].FirstRow <= row)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return found >= 0 && row < ranges[found].End;
    }
}
