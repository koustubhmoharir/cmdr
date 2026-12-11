using Csvedit.Core.Csv;
using Csvedit.Core.Formulas;

namespace Csvedit.Core.Document;

/// <summary>
/// An immutable view of a document's rows at one version, for reading on another thread (the search). It holds the overlay's
/// <see cref="OverlayCapture"/>, a copy of the index's pages so far and the source the pages are read from: no decoded rows. Built on
/// the UI thread by <see cref="CsvDocument.Snapshot"/>. Its base rows are read through a <see cref="SnapshotReader"/>, one per thread.
/// </summary>
/// <remarks>
/// The source must stay open while the snapshot is read: a snapshot of a generation that has been dropped (or of a document that has
/// been disposed) fails its reads with an IOException or ObjectDisposedException. A reader reads the file in place, as the index scan
/// does; a file changed on disk is seen as an IOException when a page no longer reads in full.
/// </remarks>
public sealed class DocumentSnapshot
{
    private readonly OverlayCapture _capture;
    private readonly IReadOnlyList<IndexPage> _pages;
    private readonly IByteSource _source;
    private readonly CsvFormat _format;

    // The first document row of each piece, and the row count after the last one.
    private readonly long[] _starts;

    internal DocumentSnapshot(long version, OverlayCapture capture, IReadOnlyList<IndexPage> pages, IByteSource source, CsvFormat format, FormulaSet formulas)
    {
        Version = version;
        Formulas = formulas;
        _capture = capture;
        _pages = pages;
        _source = source;
        _format = format;

        _starts = new long[capture.Pieces.Count + 1];
        for (int i = 0; i < capture.Pieces.Count; i++)
        {
            _starts[i + 1] = _starts[i] + PieceLength(capture.Pieces[i]);
        }

        RowCount = checked((int)_starts[^1]);
    }

    /// <summary>The document version the snapshot was taken at (<see cref="CsvDocument.Version"/>).</summary>
    public long Version { get; }

    /// <summary>The formula set the snapshot was taken with.</summary>
    public FormulaSet Formulas { get; }

    /// <summary>The document rows as of the capture: the open base piece ends at the row count of the copied pages.</summary>
    public int RowCount { get; }

    /// <summary>A reader of the base rows, with its own stream. Dispose it when the work is done.</summary>
    public SnapshotReader OpenReader() => new(_source, _format, _pages);

    /// <summary>The fields of a document row, its edits applied: the fields of an inserted row, or of a base row with its edit.</summary>
    /// <param name="row">The document row, zero-based.</param>
    /// <param name="reader">The reader of the calling thread, from <see cref="OpenReader"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the snapshot.</exception>
    public IReadOnlyList<string> Fields(int row, SnapshotReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);

        int index = PieceOf(row);
        long offset = row - _starts[index];
        switch (_capture.Pieces[index])
        {
            case BasePiece basePiece:
            {
                int baseRow = basePiece.FirstRow + (int)offset;
                string?[]? edit = _capture.Edits.TryGetValue(baseRow, out string?[]? found) ? found : null;
                return Merge(reader.Record(baseRow), edit);
            }
            case InsertedPiece inserted:
                return inserted.Rows[(int)offset].Fields;
            default:
                throw new InvalidOperationException("Unknown piece.");
        }
    }

    /// <summary>
    /// The row as a replace reads it: its fields with the edits applied (as <see cref="Fields"/>), the columns whose value is truncated and
    /// not edited, and whether the row is malformed and not edited (the reading error of a base record that an edit has not replaced).
    /// An inserted row is never truncated or malformed.
    /// </summary>
    /// <param name="row">The document row, zero-based.</param>
    /// <param name="reader">The reader of the calling thread, from <see cref="OpenReader"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The row is outside the snapshot.</exception>
    public ReplaceRow RowForReplace(int row, SnapshotReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);

        int index = PieceOf(row);
        long offset = row - _starts[index];
        switch (_capture.Pieces[index])
        {
            case BasePiece basePiece:
            {
                int baseRow = basePiece.FirstRow + (int)offset;
                string?[]? edit = _capture.Edits.TryGetValue(baseRow, out string?[]? found) ? found : null;
                CsvRecord record = reader.Record(baseRow);
                string[] fields = Merge(record, edit);
                int[] truncated = record.Truncated.Length == 0 ? [] : record.Truncated.Where(column => !IsEdited(edit, column)).ToArray();
                return new ReplaceRow(fields, truncated, Malformed: edit is null && record.Error is not null);
            }
            case InsertedPiece inserted:
                return new ReplaceRow(inserted.Rows[(int)offset].Fields, [], Malformed: false);
            default:
                throw new InvalidOperationException("Unknown piece.");
        }
    }

    // Whether a base field has an edit (a non-null entry of the row's edit).
    private static bool IsEdited(string?[]? edit, int column) => edit is not null && column < edit.Length && edit[column] is not null;

    // The number of rows a piece holds: the captured count of a base piece (the open one included), the row count of an inserted one.
    private static long PieceLength(Piece piece) => piece switch
    {
        BasePiece basePiece => basePiece.Count,
        InsertedPiece inserted => inserted.Rows.Count,
        _ => throw new InvalidOperationException("Unknown piece."),
    };

    // The last piece that starts at or before the row. Empty pieces start where the next one does, so this is the piece that holds the row.
    private int PieceOf(int row)
    {
        int low = 0;
        int high = _capture.Pieces.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_starts[middle] <= row) low = middle;
            else high = middle - 1;
        }

        return low;
    }

    // The fields of a base record with its edit applied, as Overlay merges them: the longer of the two counts, each field from the edit when set.
    private static string[] Merge(CsvRecord record, string?[]? edit)
    {
        int count = Math.Max(record.Fields.Length, edit?.Length ?? 0);
        var fields = new string[count];
        for (int i = 0; i < count; i++)
        {
            if (edit is not null && i < edit.Length && edit[i] is { } value)
            {
                fields[i] = value;
            }
            else
            {
                fields[i] = i < record.Fields.Length ? record.Fields[i] : string.Empty;
            }
        }

        return fields;
    }
}
