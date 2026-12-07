using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// The range edits that turn the base file into the document's rows, for <see cref="CsvFile.ReplaceRanges(Stream, Stream, CsvFormat, IReadOnlyList{CsvRangeEdit}, string)"/>.
/// <para>
/// The base rows are walked in document order with <c>next</c>, the next base row that may be copied in place. A base piece that starts
/// at or after <c>next</c> is in place: its rows are copied where they are, except the edited ones, which are edits of their own; the
/// base rows between <c>next</c> and its first row are not at this position, so their bytes are deleted here (as part of the gap). A
/// base piece that starts before <c>next</c> (rows moved up from later) is written at the current position, and its source is deleted
/// in its own gap. Everything between two in-place runs is one gap: one <see cref="CsvRangeEdit"/> that covers the source bytes not
/// copied and writes the rows of the pieces placed there. An inserted piece is written at the current position.
/// </para>
/// <para>
/// The written rows are lazy: a run of base rows is one segment, built row by row when the writer reads it, so a large move holds one
/// object for the run, not one per row. A base row is fetched once when the plan is built (for the edits' and gaps' byte positions),
/// once when the writer validates the edits and once when it writes them.
/// </para>
/// <para>
/// Header: an edited header is a <see cref="EditedRow"/> over the header record. The writer ends every edited row with the layout's
/// newline, so an edited header (and any edited row) takes the file's newline, not its own; the untouched rows keep theirs.
/// </para>
/// <para>
/// Skipped lines: when the text is replaced, the replacement is written as is, with the newline appended when it is not empty and
/// does not end with CR or LF.
/// </para>
/// <para>
/// An open piece whose count is not known (<paramref name="baseRowCount"/> is -1, the index still scanning) runs to the end of the
/// file: it is in place up to the end, or it cannot be written (its rows cannot be listed); the plan then throws.
/// </para>
/// </summary>
public static class SavePlan
{
    /// <summary>Builds the edits of a capture.</summary>
    /// <param name="overlay">The captured overlay.</param>
    /// <param name="start">Where the data starts in the base: the skipped lines' end and the header.</param>
    /// <param name="header">The header record, or null when the file has no header row.</param>
    /// <param name="baseRowCount">The data rows of the base once the whole base is indexed, or -1 while the index is still scanning.</param>
    /// <param name="baseRecord">The record of base row r; valid for every row of the base when the count is known, else for the rows indexed.</param>
    /// <param name="sourceLength">The base's length in bytes.</param>
    /// <param name="newline">The newline written after an edited, inserted or moved-in row and in front of a replaced skipped-lines text.</param>
    /// <param name="bomLength">The byte length of the encoding's byte order mark (CsvFile.BomLength).</param>
    /// <returns>Edits sorted by position, non-overlapping, for <see cref="CsvFile.ReplaceRanges(Stream, Stream, CsvFormat, IReadOnlyList{CsvRangeEdit}, string)"/>.</returns>
    /// <exception cref="ArgumentException">The header is edited but there is no header, or the pieces do not fit the base.</exception>
    /// <exception cref="InvalidOperationException">A piece of unknown count is written out of place (the index is still scanning).</exception>
    public static IReadOnlyList<CsvRangeEdit> Build(OverlayCapture overlay, DataStart start, CsvRecord? header, int baseRowCount,
        Func<int, CsvRecord> baseRecord, long sourceLength, string newline, int bomLength)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(baseRecord);
        ArgumentNullException.ThrowIfNull(newline);
        ArgumentOutOfRangeException.ThrowIfLessThan(baseRowCount, -1);
        if (newline is not ("\r\n" or "\n" or "\r"))
        {
            throw new ArgumentException("Newline must be CRLF, LF or CR.", nameof(newline));
        }

        var edits = new List<CsvRangeEdit>();
        if (overlay.SkippedText is { } skipped)
        {
            edits.Add(new CsvRangeEdit(bomLength, start.SkippedEnd, [new TextRow(WithNewline(skipped, newline))]));
        }

        if (overlay.HeaderEdit is { } headerEdit)
        {
            if (header is null)
            {
                throw new ArgumentException("The header is edited but the file has no header row.", nameof(overlay));
            }

            edits.Add(new CsvRangeEdit(header.Start, header.End, [new EditedRow(header, Padded(header, headerEdit))]));
        }

        var walk = new DataWalk(overlay, start, baseRowCount, baseRecord, sourceLength, newline, edits);
        walk.Run();
        return edits;
    }

    /// <summary>The replacement text with the newline appended, unless it is empty or already ends with a line break.</summary>
    private static string WithNewline(string text, string newline) =>
        text.Length == 0 || text[^1] is '\r' or '\n' ? text : text + newline;

    /// <summary>
    /// The fields of an edit padded to the record's field count, as the overlay reads the row: a null entry is the original field, a
    /// field the original does not have and a null entry is empty.
    /// </summary>
    private static string?[] Padded(CsvRecord record, string?[] edit)
    {
        int count = Math.Max(record.Fields.Length, edit.Length);
        var fields = new string?[count];
        for (int i = 0; i < count; i++)
        {
            if (i < edit.Length && edit[i] is { } value)
            {
                fields[i] = value;
            }
            else if (i >= record.Fields.Length)
            {
                fields[i] = string.Empty;
            }
        }

        return fields;
    }

    /// <summary>The state of the walk over the pieces of the data rows.</summary>
    private sealed class DataWalk
    {
        private readonly OverlayCapture _overlay;
        private readonly DataStart _start;
        private readonly int _baseRowCount;
        private readonly Func<int, CsvRecord> _baseRecord;
        private readonly long _sourceLength;
        private readonly string _newline;
        private readonly List<CsvRangeEdit> _edits;
        private readonly int[] _editRows;

        /// <summary>The written rows waiting for the gap that is open at the current source position.</summary>
        private readonly List<RowSegment> _pending = [];

        /// <summary>The next base row that may be copied in place.</summary>
        private int _next;

        /// <summary>True when the in-place rows run to the end of the file (an open piece of unknown count).</summary>
        private bool _toEnd;

        /// <summary>The source offset where the in-place rows end: where the open gap starts.</summary>
        private long _gapStart;

        public DataWalk(OverlayCapture overlay, DataStart start, int baseRowCount, Func<int, CsvRecord> baseRecord,
            long sourceLength, string newline, List<CsvRangeEdit> edits)
        {
            _overlay = overlay;
            _start = start;
            _baseRowCount = baseRowCount;
            _baseRecord = baseRecord;
            _sourceLength = sourceLength;
            _newline = newline;
            _edits = edits;
            _editRows = overlay.Edits.Keys.Order().ToArray();
            _gapStart = start.Offset;
        }

        public void Run()
        {
            foreach (Piece piece in _overlay.Pieces)
            {
                switch (piece)
                {
                    case InsertedPiece inserted:
                        if (inserted.Rows.Count > 0)
                        {
                            _pending.Add(new FieldsSegment(inserted.Rows));
                        }

                        break;
                    case BasePiece basePiece:
                        PlaceBasePiece(basePiece);
                        break;
                    default:
                        throw new InvalidOperationException("Unknown piece.");
                }
            }

            if (_baseRowCount < 0 && !_toEnd)
            {
                throw new InvalidOperationException("The base is still being indexed and no open piece runs to the end of the file.");
            }

            CloseGap(_sourceLength);
        }

        private void PlaceBasePiece(BasePiece piece)
        {
            int first = piece.FirstRow;
            int count = piece.IsOpen ? (_baseRowCount >= 0 ? _baseRowCount - first : -1) : piece.Count;
            if (count == 0)
            {
                return;
            }

            if (count > 0 && _baseRowCount >= 0 && (long)first + count > _baseRowCount)
            {
                throw new ArgumentException("A piece runs past the end of the base.", nameof(_overlay));
            }

            bool unknown = count < 0;
            if (!_toEnd && first >= _next)
            {
                // In place: the gap before it (the rows not at this position) is closed, then its edited rows are edits.
                CloseGap(first == _next ? _gapStart : Position(first));
                AddEditedRows(first, unknown ? int.MaxValue : first + count);
                if (unknown)
                {
                    _toEnd = true;
                    _gapStart = _sourceLength;
                }
                else
                {
                    _next = first + count;
                    _gapStart = _baseRecord(_next - 1).End;
                }

                return;
            }

            if (unknown)
            {
                throw new InvalidOperationException("A base piece of unknown length is written out of place: the index is still scanning.");
            }

            _pending.Add(new BaseSegment(first, count, _overlay.Edits, _baseRecord));
        }

        /// <summary>Adds an edit for each edited base row in [first, end), in order.</summary>
        private void AddEditedRows(int first, int end)
        {
            int i = LowerBound(first);
            for (; i < _editRows.Length && _editRows[i] < end; i++)
            {
                int row = _editRows[i];
                CsvRecord record = _baseRecord(row);
                var edited = new EditedRow(record, Padded(record, _overlay.Edits[row]));
                _edits.Add(new CsvRangeEdit(record.Start, record.End, [edited]));
            }
        }

        private int LowerBound(int value)
        {
            int lo = 0;
            int hi = _editRows.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                if (_editRows[mid] < value)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            return lo;
        }

        /// <summary>The source offset of base row r: the start of the row, or the end of the data when r is past the last row.</summary>
        private long Position(int row) => row == 0 ? _start.Offset : _baseRecord(row - 1).End;

        /// <summary>Closes the open gap from its start to gapEnd, as one edit, when it deletes bytes or writes rows.</summary>
        private void CloseGap(long gapEnd)
        {
            if (_pending.Count == 0 && gapEnd == _gapStart)
            {
                return;
            }

            _edits.Add(new CsvRangeEdit(_gapStart, gapEnd, new SegmentedRows(_pending.ToArray())));
            _pending.Clear();
        }
    }

    /// <summary>One run of the rows written at one place; rows are built when read.</summary>
    private abstract class RowSegment
    {
        public abstract int Count { get; }

        public abstract CsvOutputRow Get(int index);
    }

    /// <summary>A run of base rows written out of place: raw, or edited when the row has an edit.</summary>
    private sealed class BaseSegment(int first, int count, IReadOnlyDictionary<int, string?[]> edits, Func<int, CsvRecord> baseRecord) : RowSegment
    {
        public override int Count => count;

        public override CsvOutputRow Get(int index)
        {
            int row = first + index;
            CsvRecord record = baseRecord(row);
            return edits.TryGetValue(row, out string?[]? edit)
                ? new EditedRow(record, Padded(record, edit))
                : new RawRow(record);
        }
    }

    /// <summary>A run of inserted rows.</summary>
    private sealed class FieldsSegment(IReadOnlyList<InsertedRow> rows) : RowSegment
    {
        public override int Count => rows.Count;

        public override CsvOutputRow Get(int index) => new FieldsRow(rows[index].Fields);
    }

    /// <summary>The rows of a gap as a read-only list over its segments, built per index: O(log segments) per access.</summary>
    private sealed class SegmentedRows : IReadOnlyList<CsvOutputRow>
    {
        private readonly RowSegment[] _segments;

        /// <summary>The index of the first row of each segment, then the total count.</summary>
        private readonly int[] _starts;

        public SegmentedRows(RowSegment[] segments)
        {
            _segments = segments;
            _starts = new int[segments.Length + 1];
            for (int i = 0; i < segments.Length; i++)
            {
                _starts[i + 1] = checked(_starts[i] + segments[i].Count);
            }
        }

        public int Count => _starts[^1];

        public CsvOutputRow this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                // The last segment that starts at or before index; every segment is non-empty, so the starts are strictly increasing.
                int lo = 0;
                int hi = _segments.Length - 1;
                while (lo < hi)
                {
                    int mid = (lo + hi + 1) >>> 1;
                    if (_starts[mid] <= index)
                    {
                        lo = mid;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                return _segments[lo].Get(index - _starts[lo]);
            }
        }

        public IEnumerator<CsvOutputRow> GetEnumerator()
        {
            for (int i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
