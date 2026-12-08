namespace Csvedit.Core.Csv;

/// <summary>
/// The column operations of the stream form: inserting and deleting fields in every record from a start offset on. Records that do not
/// change are copied raw; a changed record keeps its surviving fields as their raw bytes (malformed records excepted, see
/// <see cref="InsertColumns"/>) and its terminator.
/// </summary>
public static partial class CsvFile
{
    /// <summary>
    /// Inserts count empty fields at column index at in every record from start on. A record with at least at fields gets the new fields at
    /// that position (<c>a,b</c> with at 1 becomes <c>a,,b</c>; with at 2, <c>a,b,</c>); a record with fewer fields is copied raw. The bytes before
    /// start are copied raw, and the records from start to the end are transformed.
    /// </summary>
    /// <remarks>
    /// A changed record is written with each surviving field as its raw bytes (its quoting and content unchanged), its terminator copied raw, and the
    /// new fields as empty text, or as <c>""</c> when the format's QuoteAll is set. A malformed record is written well-formed: each surviving field
    /// is formatted from its value: a field that was quoted in the file stays quoted, as in <c>WriteEditedRow</c>, and the others are quoted only
    /// when they need quotes (or QuoteAll). A value that is truncated in a malformed record cannot be written
    /// faithfully, so such a record is refused.
    /// </remarks>
    /// <param name="source">The file, readable and seekable; it must not change during the call.</param>
    /// <param name="target">Receives the whole output; only written, never sought or measured.</param>
    /// <param name="format">The encoding, delimiter, quoting and limits of the file.</param>
    /// <param name="start">The byte offset where the records to transform begin. A header is transformed when start is its offset.</param>
    /// <param name="at">The 0-based column index where the fields are inserted.</param>
    /// <param name="count">The number of empty fields inserted, at least 1.</param>
    /// <param name="cancellation">Checked every 1,000 records.</param>
    /// <param name="progress">Called with the number of records read so far, every 1,000 records; null for none.</param>
    /// <returns>The number of records written with changed fields.</returns>
    /// <exception cref="ArgumentOutOfRangeException">at is negative, or count is less than 1.</exception>
    /// <exception cref="CsvColumnsException">
    /// A record has hidden fields (more fields than the format's limit), or a malformed record that must change has a truncated value. Its
    /// <see cref="CsvColumnsException.Record"/> is the 0-based index counted from start.
    /// </exception>
    public static long InsertColumns(Stream source, Stream target, CsvFormat format, long start, int at, int count,
        CancellationToken cancellation = default, Action<long>? progress = null)
    {
        ValidateInsert(at, count);
        return RewriteColumns(source, target, format, start, record => InsertedSources(record.Fields.Length, at, count), cancellation, progress);
    }

    /// <summary>
    /// Deletes the fields at the given 0-based column indices from every record from start on. A record that has none of them (or fewer fields
    /// than the lowest of them) is copied raw. A record that loses all its fields is written as <c>""</c>, as an empty row is. The output of a
    /// changed record is written as described for <see cref="InsertColumns"/>.
    /// </summary>
    /// <param name="source">The file, readable and seekable; it must not change during the call.</param>
    /// <param name="target">Receives the whole output; only written, never sought or measured.</param>
    /// <param name="format">The encoding, delimiter, quoting and limits of the file.</param>
    /// <param name="start">The byte offset where the records to transform begin. A header is transformed when start is its offset.</param>
    /// <param name="columns">The column indices to delete: sorted ascending, distinct and not negative, at least one.</param>
    /// <param name="cancellation">Checked every 1,000 records.</param>
    /// <param name="progress">Called with the number of records read so far, every 1,000 records; null for none.</param>
    /// <returns>The number of records written with changed fields.</returns>
    /// <exception cref="ArgumentException">The list is empty, unsorted or has a duplicate.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A column index is negative.</exception>
    /// <exception cref="CsvColumnsException">As for <see cref="InsertColumns"/>.</exception>
    public static long DeleteColumns(Stream source, Stream target, CsvFormat format, long start, IReadOnlyList<int> columns,
        CancellationToken cancellation = default, Action<long>? progress = null)
    {
        int[] deleted = ValidateDelete(columns);
        return RewriteColumns(source, target, format, start, record => DeletedSources(record, deleted), cancellation, progress);
    }

    /// <summary>The arguments of an insert, checked before any work starts.</summary>
    internal static void ValidateInsert(int at, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(at);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
    }

    /// <summary>The column indices of a delete, checked before any work starts: non-empty, non-negative, sorted and distinct. Returns them as an array.</summary>
    internal static int[] ValidateDelete(IReadOnlyList<int> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        if (columns.Count == 0) throw new ArgumentException("No columns are given.", nameof(columns));
        for (int i = 0; i < columns.Count; i++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(columns[i], nameof(columns));
            if (i > 0 && columns[i] <= columns[i - 1]) throw new ArgumentException("The columns must be sorted ascending and distinct.", nameof(columns));
        }

        return columns.ToArray();
    }

    /// <summary>
    /// The source of each output field of an inserted record: the original field index, or -1 for a new empty field. Null when the record
    /// has fewer fields than at and is copied raw.
    /// </summary>
    private static int[]? InsertedSources(int fieldCount, int at, int count)
    {
        if (fieldCount < at) return null;
        var sources = new int[fieldCount + count];
        for (int k = 0; k < sources.Length; k++)
        {
            sources[k] = k < at ? k : k < at + count ? -1 : k - count;
        }

        return sources;
    }

    /// <summary>The source of each output field of a record with the deleted columns removed; null when the record has none of them.</summary>
    private static int[]? DeletedSources(CsvRecord record, int[] deleted)
    {
        int fieldCount = record.Fields.Length;
        if (deleted[0] >= fieldCount) return null;
        var kept = new List<int>(fieldCount);
        for (int i = 0; i < fieldCount; i++)
        {
            if (Array.BinarySearch(deleted, i) < 0) kept.Add(i);
        }

        return kept.Count == fieldCount ? null : kept.ToArray();
    }

    /// <summary>
    /// The shared loop of the column operations. Every record from start on is read; a record with hidden fields is refused, and a record for which
    /// sourcesOf returns null is copied raw; the others are written with their sources (see <see cref="WriteColumns"/>).
    /// </summary>
    private static long RewriteColumns(Stream source, Stream target, CsvFormat format, long start, Func<CsvRecord, int[]?> sourcesOf,
        CancellationToken cancellation, Action<long>? progress)
    {
        ValidateFormat(format);
        var encoding = CsvUnitReader.TextEncoding(format.Encoding);
        long rowsChanged = 0;
        cancellation.ThrowIfCancellationRequested();
        var window = new byte[BufferSize];
        var r = OpenAt(source, format.Encoding, start);
        CopyRange(source, target, window, 0, r.Pos);
        long copied = r.Pos;   // bytes before this offset are already in the target
        for (int read = 1; r.HasUnit; read++)
        {
            if (read % CancellationInterval == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                progress?.Invoke(read);
            }

            var record = CsvParser.ReadRecord(r, format);
            if (record.HiddenFields > 0)
                throw new CsvColumnsException(read - 1L, CsvColumnsProblem.HiddenFields);
            int[]? sources = sourcesOf(record);
            if (sources is null) continue;
            if (record.Error != null && sources.Any(original => original >= 0 && record.Truncated.Contains(original)))
                throw new CsvColumnsException(read - 1L, CsvColumnsProblem.TruncatedMalformed);

            CopyRange(source, target, window, copied, record.Start);
            WriteColumns(record, sources, format.Delimiter, format.QuoteAll,
                QuotedInOriginal(source, format.Encoding, record),
                (from, to) => CopyRange(source, target, window, from, to),
                text => target.Write(encoding.GetBytes(text)));
            CopyRange(source, target, window, record.End - record.TerminatorLength, record.End);
            copied = record.End;
            rowsChanged++;
        }
        CopyRange(source, target, window, copied, source.Length);
        return rowsChanged;
    }

    /// <summary>
    /// Writes a changed record without its terminator. sources[k] is the original field of output field k, or -1 for a new empty field. A surviving field
    /// of a well-formed record is copied raw; of a malformed record it is formatted from its value, quoted when it was quoted in the source (or QuoteAll).
    /// A record with no text is written as "", as <see cref="WriteEditedRow"/> does.
    /// </summary>
    private static void WriteColumns(CsvRecord record, IReadOnlyList<int> sources, char delimiter, bool quoteAll,
        Func<int, bool> originalQuoted, Action<long, long> copy, Action<string> write)
    {
        bool malformed = record.Error is not null;
        bool empty = sources.Count == 0;
        if (sources.Count == 1)
        {
            int only = sources[0];
            empty = only < 0 || (malformed ? record.Fields[only].Length == 0 : record.Spans[only].End == record.Spans[only].Start);
        }

        if (empty)
        {
            write("\"\"");
            return;
        }

        string separator = delimiter.ToString();
        for (int k = 0; k < sources.Count; k++)
        {
            if (k > 0) write(separator);
            int original = sources[k];
            if (original < 0) write(quoteAll ? "\"\"" : string.Empty);
            else if (malformed) write(FormatField(record.Fields[original], delimiter, quoteAll || originalQuoted(original)));
            else copy(record.Spans[original].Start, record.Spans[original].End);
        }
    }
}
