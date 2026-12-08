using System.Text;

namespace Csvedit.Core.Csv;

/// <summary>
/// Byte-offset CSV reading and page replacement. Readers never load the whole file;
/// unchanged records are written back byte for byte.
/// </summary>
public static partial class CsvFile
{
    private const int BufferSize = 64 * 1024;
    private const int CancellationInterval = 1000;
    private const string DelimiterCandidates = ",\t;|";
    private static readonly char[] QuoteOrLineBreak = ['"', '\r', '\n'];

    public static int BomLength(CsvEncoding encoding) => encoding switch
    {
        CsvEncoding.Utf8 => 0,
        CsvEncoding.Utf8Bom => 3,
        CsvEncoding.Utf16LE or CsvEncoding.Utf16BE => 2,
        _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
    };

    internal const string ZipWorkbookMessage = "The file is an Excel workbook (.xlsx) or another ZIP package, not a CSV file: open the original CSV file. Saving a workbook as CSV from Excel can change the data unintentionally, such as dates, numbers with leading zeros and long numbers.";
    internal const string OleWorkbookMessage = "The file is an Excel 97-2003 workbook (.xls), not a CSV file: open the original CSV file. Saving a workbook as CSV from Excel can change the data unintentionally, such as dates, numbers with leading zeros and long numbers.";

    private static readonly byte[] ZipSignature = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] OleSignature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    /// <summary>
    /// Detects the encoding from the BOM and validates the whole stream in bounded chunks. A workbook (a ZIP or OLE2
    /// signature) is refused before anything else, with the encoding UTF-8 and the message explaining why.
    /// </summary>
    public static CsvEncodingCheck DetectAndValidate(Stream stream)
    {
        if (WorkbookMessage(stream) is { } workbook) return new CsvEncodingCheck(CsvEncoding.Utf8, workbook);
        var encoding = DetectEncoding(stream);
        string? error = encoding is CsvEncoding.Utf8 or CsvEncoding.Utf8Bom
            ? ValidateUtf8(stream, BomLength(encoding))
            : ValidateUtf16(stream, encoding);
        return new CsvEncodingCheck(encoding, error);
    }

    /// <summary>The first terminator within the first 64 KB; "\r\n" when there is none.</summary>
    public static string DetectNewline(Stream stream, CsvEncoding encoding)
    {
        var r = new CsvUnitReader(stream, encoding, BomLength(encoding));
        long limit = Math.Min(stream.Length, BufferSize);
        while (r.Pos < limit && r.HasUnit)
        {
            int c = r.Peek();
            if (c == CsvUnitReader.Lf) return "\n";
            if (c == CsvUnitReader.Cr)
            {
                r.Advance();
                return r.Peek() == CsvUnitReader.Lf ? "\r\n" : "\r";
            }
            r.Advance();
        }
        return "\r\n";
    }

    /// <summary>
    /// Picks the candidate delimiter whose per-line counts (outside quotes) agree most often;
    /// ',' when none occurs.
    /// </summary>
    public static char SuggestDelimiter(IReadOnlyList<CsvLine> lines)
    {
        char best = ',';
        int bestConsistent = 0, bestCount = 0;
        foreach (char candidate in DelimiterCandidates)
        {
            var frequency = new Dictionary<int, int>();
            foreach (var line in lines)
            {
                int n = CountOutsideQuotes(line.Text, candidate);
                if (n > 0) frequency[n] = frequency.GetValueOrDefault(n) + 1;
            }
            if (frequency.Count == 0) continue;
            var (count, consistent) = frequency.OrderByDescending(kv => kv.Value).ThenByDescending(kv => kv.Key).First();
            if (consistent > bestConsistent || (consistent == bestConsistent && count > bestCount))
            {
                best = candidate;
                bestConsistent = consistent;
                bestCount = count;
            }
        }
        return best;
    }

    /// <summary>Physical lines from start, ignoring quotes. A trailing unterminated line is a line. limits default to CsvReadLimits.Default.</summary>
    public static IReadOnlyList<CsvLine> ReadLines(Stream stream, CsvEncoding encoding, long start, int maxLines, CsvReadLimits? limits = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLines);
        var r = OpenAt(stream, encoding, start);
        var sink = new MemoryStream();
        var lines = new List<CsvLine>();
        var readLimits = limits ?? CsvReadLimits.Default;
        while (lines.Count < maxLines && r.HasUnit)
            lines.Add(CsvParser.ReadPhysicalLine(r, encoding, sink, readLimits));
        return lines;
    }

    /// <summary>
    /// Up to maxRecords records from start (RFC 4180, lenient). Reading stops after the record that brings the total
    /// length of the returned field strings to maxChars; at least one record is read when one remains.
    /// </summary>
    public static CsvPage ReadRecords(Stream stream, CsvFormat format, long start, int maxRecords, long maxChars = long.MaxValue)
    {
        ValidateFormat(format);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRecords);
        var r = OpenAt(stream, format.Encoding, start);
        long pageStart = r.Pos;
        var records = new List<CsvRecord>();
        long chars = 0;
        while (records.Count < maxRecords && r.HasUnit)
        {
            var record = CsvParser.ReadRecord(r, format);
            records.Add(record);
            chars += FieldChars(record);
            if (chars >= maxChars) break;
        }
        long end = records.Count > 0 ? records[^1].End : pageStart;
        return new CsvPage(pageStart, end, records, end == stream.Length);
    }

    /// <summary>
    /// Rewrites [start, end) of the file with rows, through a temp file in the same directory.
    /// originals are the records of that range, as read by ReadRecords. Implemented with <see cref="ReplaceRanges"/>.
    /// </summary>
    public static CsvSaveResult ReplaceRange(string path, CsvFormat format, long start, long end,
        IReadOnlyList<CsvRecord> originals, IReadOnlyList<CsvRowEdit> rows, string newline)
    {
        ValidateFormat(format);
        ValidateNewline(newline);
        if (start < BomLength(format.Encoding) || start > end || end > new FileInfo(path).Length)
            throw new ArgumentOutOfRangeException(nameof(end), "The range is outside the file.");

        var output = rows.Select<CsvRowEdit, CsvOutputRow>(row => row switch
        {
            KeepRow keep => new RawRow(originals[keep.Index]),
            NewValues values => new FieldsRow(values.Fields),
            _ => throw new ArgumentException("Unknown row edit.", nameof(rows)),
        }).ToList();
        long delta = ReplaceRanges(path, format, [new CsvRangeEdit(start, end, output)], newline).Deltas[0];
        return new CsvSaveResult(end + delta, delta);
    }

    /// <summary>
    /// Applies sorted, non-overlapping edits in one streaming pass through a temp file in the same directory,
    /// then replaces the file. Bytes outside the edits are copied unchanged.
    /// </summary>
    public static CsvRangesResult ReplaceRanges(string path, CsvFormat format, IReadOnlyList<CsvRangeEdit> edits, string newline)
    {
        ValidateFormat(format);
        ValidateNewline(newline);
        string temp = TempPath(path);
        try
        {
            CsvRangesResult result;
            using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                result = ReplaceRanges(source, target, format, edits, newline);
            File.Move(temp, path, overwrite: true);
            return result;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>
    /// The stream form of <see cref="ReplaceRanges(string, CsvFormat, IReadOnlyList{CsvRangeEdit}, string)"/>: writes the
    /// whole output to target. target may be any writable stream (it is only written, never sought or measured); nothing is
    /// written to source, which must be readable and seekable and must not change during the call. Deltas are counted from the bytes written.
    /// </summary>
    public static CsvRangesResult ReplaceRanges(Stream source, Stream target, CsvFormat format, IReadOnlyList<CsvRangeEdit> edits, string newline)
    {
        ValidateFormat(format);
        ValidateNewline(newline);
        var encoding = CsvUnitReader.TextEncoding(format.Encoding);
        int bom = BomLength(format.Encoding);
        var deltas = new long[edits.Count];
        var window = new byte[BufferSize];
        long length = source.Length;
        ValidateEdits(edits, format, length);
        long written = 0;   // bytes written to target so far
        int last = CsvUnitReader.Lf;   // the last code unit written; the start of the output counts as a line start

        void CopySource(long from, long to)
        {
            if (to <= from) return;
            // A CR that ends the output and an LF that starts the copy would read as one line break.
            if (last == CsvUnitReader.Cr && UnitAt(source, format.Encoding, from) == CsvUnitReader.Lf) Emit("\n");
            CopyRange(source, target, window, from, to);
            written += to - from;
            last = LastUnit(source, format.Encoding, to);
        }

        void Write(string text)
        {
            if (text.Length == 0) return;
            if (text[0] == '\n' && last == CsvUnitReader.Cr) Emit("\n");
            Emit(text);
        }

        void Emit(string text)
        {
            byte[] bytes = encoding.GetBytes(text);
            target.Write(bytes);
            written += bytes.Length;
            last = text[^1];
        }

        // The file ends without a terminator: a row that ends the file must not get one either.
        bool unterminated = length > bom && !IsBreak(LastUnit(source, format.Encoding, length));
        long position = 0;
        for (int e = 0; e < edits.Count; e++)
        {
            var edit = edits[e];
            CopySource(position, edit.Start);
            long before = written;
            if (edit.Rows.Count > 0 && edit.Start > bom && !IsBreak(last)) Write(newline);
            bool atEnd = edit.End == length;
            for (int i = 0; i < edit.Rows.Count; i++)
            {
                bool omit = atEnd && unterminated && i == edit.Rows.Count - 1;
                switch (edit.Rows[i])
                {
                    case RawRow raw when omit:
                        CopySource(raw.Record.Start, raw.Record.End - raw.Record.TerminatorLength);
                        break;
                    case RawRow raw:
                        CopySource(raw.Record.Start, raw.Record.End);
                        // Only a record that ends the file lacks a terminator, so the newline that follows it is written here.
                        if (raw.Record.TerminatorLength == 0 && raw.Record.End == length) Write(newline);
                        break;
                    case FieldsRow fields:
                        Write(FormatRecord(fields.Fields, format.Delimiter, format.QuoteAll) + (omit ? "" : newline));
                        break;
                    case TextRow text:
                        Write(text.Text);
                        break;
                    case EditedRow edited:
                        WriteEditedRow(edited.Original, edited.Fields, format.Delimiter, format.QuoteAll,
                            QuotedInOriginal(source, format.Encoding, edited.Original), CopySource, Write);
                        if (!omit) Write(newline);
                        break;
                    default:
                        throw new ArgumentException("Unknown output row.", nameof(edits));
                }
            }
            deltas[e] = written - before - (edit.End - edit.Start);
            position = edit.End;
        }
        CopySource(position, length);
        return new CsvRangesResult(deltas);
    }

    /// <summary>The offset moved by the edits that end at or before it. An offset inside an edit is not defined.</summary>
    public static long ShiftOffset(long offset, IReadOnlyList<CsvRangeEdit> edits, CsvRangesResult result)
    {
        if (result.Deltas.Count != edits.Count)
            throw new ArgumentException("The result does not belong to these edits.", nameof(result));
        long shift = 0;
        for (int i = 0; i < edits.Count; i++)
            if (edits[i].End <= offset) shift += result.Deltas[i];
        return offset + shift;
    }

    /// <summary>
    /// Reads records from start and returns up to maxMatches matching records, stopping right after the last one
    /// so that the next scan can resume at ResumeOffset. rowNumber is the 1-based number of the record at start.
    /// The scan also stops after the matching record that brings the length of the returned field strings to maxChars.
    /// </summary>
    /// <exception cref="CsvSearchTimeoutException">The search pattern timed out.</exception>
    public static CsvScanResult Scan(Stream stream, CsvFormat format, long start, long rowNumber, CsvSearch search,
        int maxMatches, long maxChars = long.MaxValue, CancellationToken cancellation = default)
    {
        ValidateFormat(format);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxMatches, 1);
        cancellation.ThrowIfCancellationRequested();
        var r = OpenAt(stream, format.Encoding, start);
        var matches = new List<CsvMatch>();
        long number = rowNumber;
        long chars = 0;
        for (int read = 1; r.HasUnit; read++)
        {
            if (read % CancellationInterval == 0) cancellation.ThrowIfCancellationRequested();
            var record = CsvParser.ReadRecord(r, format);
            bool isMatch = search.IsMatch(record.Fields);
            ThrowIfSearchTimedOut(search);
            if (isMatch)
            {
                matches.Add(new CsvMatch(record, number));
                chars += FieldChars(record);
                if (matches.Count == maxMatches || chars >= maxChars)
                    return new CsvScanResult(matches, record.End, number + 1, !r.HasUnit);
            }
            number++;
        }
        return new CsvScanResult(matches, stream.Length, number, true);
    }

    /// <summary>The number of matching records from start to the end of the stream.</summary>
    /// <exception cref="CsvSearchTimeoutException">The search pattern timed out.</exception>
    public static long Count(Stream stream, CsvFormat format, long start, CsvSearch search, CancellationToken cancellation = default)
    {
        ValidateFormat(format);
        cancellation.ThrowIfCancellationRequested();
        var r = OpenAt(stream, format.Encoding, start);
        long count = 0;
        for (int read = 1; r.HasUnit; read++)
        {
            if (read % CancellationInterval == 0) cancellation.ThrowIfCancellationRequested();
            bool isMatch = search.IsMatch(CsvParser.ReadRecord(r, format).Fields);
            ThrowIfSearchTimedOut(search);
            if (isMatch) count++;
        }
        return count;
    }

    /// <summary>
    /// Replaces the matching fields of every record from start on, through a temp file that replaces the file at the end.
    /// A changed record is written with its unchanged fields, hidden fields and terminator copied raw; other records are
    /// copied raw. Malformed records and truncated values are never changed. A timed-out search throws and leaves the file untouched.
    /// </summary>
    /// <exception cref="CsvSearchTimeoutException">The search pattern timed out.</exception>
    public static CsvReplaceAllResult ReplaceAll(string path, CsvFormat format, long start, CsvSearch search,
        string replacement, CancellationToken cancellation = default)
    {
        ValidateFormat(format);
        string temp = TempPath(path);
        try
        {
            CsvReplaceAllResult result;
            using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                result = ReplaceAll(source, target, format, start, search, replacement, cancellation);
            // Nothing changed: the file is left untouched.
            if (result.RowsChanged > 0) File.Move(temp, path, overwrite: true);
            return result;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>
    /// The stream form of <see cref="ReplaceAll(string, CsvFormat, long, CsvSearch, string, CancellationToken)"/>: always writes
    /// the whole output to target, changed or not. target may be any writable stream (it is only written, never sought or measured);
    /// nothing is written to source, which must be readable and seekable and must not change during the call.
    /// </summary>
    /// <param name="cancellation">Checked every 1,000 records.</param>
    /// <param name="firstRecord">The first record to change, 0-based and counted from <paramref name="start"/>. Earlier records are copied raw.</param>
    /// <param name="count">The number of records from <paramref name="firstRecord"/> to consider; the records after them are copied raw. Records
    /// outside the range are never changed and never counted.</param>
    /// <param name="progress">Called with the number of records read so far, every 1,000 records; null for none.</param>
    /// <exception cref="ArgumentOutOfRangeException">The first record or the count is negative.</exception>
    public static CsvReplaceAllResult ReplaceAll(Stream source, Stream target, CsvFormat format, long start, CsvSearch search,
        string replacement, CancellationToken cancellation = default, long firstRecord = 0, long count = long.MaxValue,
        Action<long>? progress = null)
    {
        ValidateFormat(format);
        ArgumentOutOfRangeException.ThrowIfNegative(firstRecord);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var encoding = CsvUnitReader.TextEncoding(format.Encoding);
        long rowsChanged = 0, malformedSkipped = 0, truncatedSkipped = 0, cellsChanged = 0;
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

            long index = read - 1L;
            // The records from the range's end on are copied raw by the last CopyRange, without being parsed.
            if (index - firstRecord >= count) break;
            var record = CsvParser.ReadRecord(r, format);
            if (index < firstRecord) continue;
            if (record.Error != null)
            {
                if (search.IsMatch(record.Fields)) malformedSkipped++;
                ThrowIfSearchTimedOut(search);
                continue;
            }
            string[] fields = record.Fields;
            var replaced = new string?[fields.Length];
            bool changed = false;
            for (int i = 0; i < fields.Length; i++)
            {
                if (!search.AppliesTo(i)) continue;
                if (record.Truncated.Contains(i))
                {
                    if (search.IsFieldMatch(fields[i])) truncatedSkipped++;
                    continue;
                }
                string value = search.Replace(fields[i], replacement);
                if (value == fields[i]) continue;
                replaced[i] = value;
                changed = true;
                cellsChanged++;
            }
            ThrowIfSearchTimedOut(search);
            if (!changed) continue;

            CopyRange(source, target, window, copied, record.Start);
            WriteEditedRow(record, replaced, format.Delimiter, format.QuoteAll,
                QuotedInOriginal(source, format.Encoding, record),
                (from, to) => CopyRange(source, target, window, from, to),
                text => target.Write(encoding.GetBytes(text)));
            CopyRange(source, target, window, record.End - record.TerminatorLength, record.End);
            copied = record.End;
            rowsChanged++;
        }
        CopyRange(source, target, window, copied, source.Length);
        return new CsvReplaceAllResult(rowsChanged, malformedSkipped) { TruncatedSkipped = truncatedSkipped, CellsChanged = cellsChanged };
    }

    /// <summary>
    /// Joins fields with the delimiter, quoting a field that contains the delimiter, a quote, CR or LF.
    /// A record with no text, zero fields or one empty field, is written as "" so that it does not vanish.
    /// </summary>
    public static string FormatRecord(IReadOnlyList<string> fields, char delimiter) => FormatRecord(fields, delimiter, quoteAll: false);

    /// <summary>
    /// As <see cref="FormatRecord(IReadOnlyList{string}, char)"/>, and with quoteAll every field is quoted, empty ones too.
    /// The record with no text is still written as "".
    /// </summary>
    public static string FormatRecord(IReadOnlyList<string> fields, char delimiter, bool quoteAll)
    {
        ValidateDelimiter(delimiter);
        if (fields.Count == 0 || fields.Count == 1 && fields[0].Length == 0) return "\"\"";
        var sb = new StringBuilder();
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0) sb.Append(delimiter);
            sb.Append(FormatField(fields[i], delimiter, quoteAll));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Writes an edited record without its terminator; see <see cref="EditedRow"/>. A changed field is quoted when quoteAll is
    /// set or when originalQuoted(i) is true, and otherwise only when its value needs quotes.
    /// </summary>
    private static void WriteEditedRow(CsvRecord original, IReadOnlyList<string?> fields, char delimiter, bool quoteAll,
        Func<int, bool> originalQuoted, Action<long, long> copy, Action<string> write)
    {
        // A row with no text is written as "" so that it does not vanish.
        bool empty = fields.Count == 0 || fields.Count == 1 &&
            (fields[0] is { } value ? value.Length == 0 : original.Spans[0].Start == original.Spans[0].End);
        if (empty)
        {
            write("\"\"");
            return;
        }
        string separator = delimiter.ToString();
        for (int i = 0; i < fields.Count; i++)
        {
            if (i > 0) write(separator);
            if (fields[i] is { } field) write(FormatField(field, delimiter, quoteAll || originalQuoted(i)));
            // A malformed record's raw bytes hold the stray quote that broke it, so its unedited fields are written from their values: the
            // edited record is written well-formed, as the grid showed it.
            else if (original.Error is not null && i < original.Fields.Length) write(FormatField(original.Fields[i], delimiter, quoteAll || originalQuoted(i)));
            else copy(original.Spans[i].Start, original.Spans[i].End);
        }
        // The hidden fields' raw bytes start with the delimiter that follows the last returned field.
        if (original.HiddenFields > 0) copy(original.Spans[^1].End, original.End - original.TerminatorLength);
    }

    /// <summary>
    /// Whether field i of original was quoted in the source: its raw bytes start with a quote. An empty span is not quoted,
    /// and a field the original does not have is not quoted.
    /// </summary>
    private static Func<int, bool> QuotedInOriginal(Stream source, CsvEncoding encoding, CsvRecord original) => i =>
        i < original.Spans.Length && original.Spans[i].End > original.Spans[i].Start &&
        UnitAt(source, encoding, original.Spans[i].Start) == '"';

    /// <summary>A value as a field: quoted when quoted is set, or when it contains the delimiter, a quote, CR or LF.</summary>
    private static string FormatField(string field, char delimiter, bool quoted) =>
        quoted || field.IndexOf(delimiter) >= 0 || field.IndexOfAny(QuoteOrLineBreak) >= 0
            ? "\"" + field.Replace("\"", "\"\"") + "\""
            : field;

    /// <summary>
    /// True when the sample has at least one non-malformed record with a non-empty field, and every non-empty field of every
    /// non-malformed record starts with a quote in the stream. Malformed records are ignored.
    /// </summary>
    public static bool DetectQuoteAll(Stream stream, CsvFormat format, IReadOnlyList<CsvRecord> sample)
    {
        ValidateFormat(format);
        bool any = false;
        foreach (var record in sample)
        {
            if (record.Error != null) continue;
            foreach (var span in record.Spans)
            {
                if (span.End == span.Start) continue;
                if (UnitAt(stream, format.Encoding, span.Start) != '"') return false;
                any = true;
            }
        }
        return any;
    }

    /// <summary>Throws when the search has timed out: a timed-out pattern finds nothing from then on, so a whole-file operation would silently stop.</summary>
    private static void ThrowIfSearchTimedOut(CsvSearch search)
    {
        if (search.TimedOut) throw new CsvSearchTimeoutException();
    }

    /// <summary>Why an edited row cannot be written from its original, or null when it can.</summary>
    private static string? EditedRowProblem(EditedRow row, int bom, long length)
    {
        var original = row.Original;
        if (original.Start < bom || original.End > length || original.Spans.Length != original.Fields.Length ||
            original.Spans.Any(span => span.Start < bom || span.End > length))
            return "An edited row's original lies outside the file.";
        if (original.HiddenFields > 0 && row.Fields.Length != original.Fields.Length)
            return "An edited row with hidden fields must have as many fields as its original.";
        for (int i = 0; i < row.Fields.Length; i++)
        {
            if (row.Fields[i] == null && i >= original.Fields.Length)
                return "An edited row copies a field its original does not have.";
            if (row.Fields[i] != null && original.Truncated.Contains(i))
                return "An edited row changes a truncated field.";
        }
        return null;
    }

    private static void ValidateNewline(string newline)
    {
        if (newline is not ("\r\n" or "\n" or "\r"))
            throw new ArgumentException("Newline must be CRLF, LF or CR.", nameof(newline));
    }

    /// <summary>Checks the edits are sorted, non-overlapping and inside the file, before anything is written.</summary>
    private static void ValidateEdits(IReadOnlyList<CsvRangeEdit> edits, CsvFormat format, long length)
    {
        int bom = BomLength(format.Encoding), unit = CsvUnitReader.UnitSize(format.Encoding);
        long previousEnd = bom;
        foreach (var edit in edits)
        {
            bool outOfOrder = edit.Start < previousEnd || edit.Start > edit.End;
            bool outside = edit.End > length || (edit.Start - bom) % unit != 0 || (edit.End - bom) % unit != 0;
            if (outOfOrder || outside)
                throw new ArgumentException("Edits must be sorted, non-overlapping and inside the file.", nameof(edits));
            foreach (var row in edit.Rows)
            {
                if (row is RawRow raw && (raw.Record.Start < bom || raw.Record.End > length))
                    throw new ArgumentException("A raw row lies outside the file.", nameof(edits));
                if (row is EditedRow edited && EditedRowProblem(edited, bom, length) is { } problem)
                    throw new ArgumentException(problem, nameof(edits));
            }
            previousEnd = edit.End;
        }
    }

    private static string TempPath(string path) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());

    /// <summary>The code unit that ends at end (the last unit when end is the stream length).</summary>
    private static int LastUnit(Stream stream, CsvEncoding encoding, long end) =>
        UnitAt(stream, encoding, end - CsvUnitReader.UnitSize(encoding));

    /// <summary>The code unit that starts at offset.</summary>
    private static int UnitAt(Stream stream, CsvEncoding encoding, long offset)
    {
        int unit = CsvUnitReader.UnitSize(encoding);
        Span<byte> bytes = stackalloc byte[2];
        stream.Seek(offset, SeekOrigin.Begin);
        stream.ReadExactly(bytes[..unit]);
        if (unit == 1) return bytes[0];
        return encoding == CsvEncoding.Utf16BE ? bytes[0] << 8 | bytes[1] : bytes[1] << 8 | bytes[0];
    }

    private static bool IsBreak(int unit) => unit is CsvUnitReader.Cr or CsvUnitReader.Lf;

    /// <summary>Copies source bytes [from, to) to target, using window as the copy buffer.</summary>
    private static void CopyRange(Stream source, Stream target, byte[] window, long from, long to)
    {
        source.Seek(from, SeekOrigin.Begin);
        for (long left = to - from; left > 0;)
        {
            int n = source.Read(window, 0, (int)Math.Min(window.Length, left));
            if (n == 0) throw new IOException("The file changed while it was being saved.");
            target.Write(window, 0, n);
            left -= n;
        }
    }

    /// <summary>The message for a stream that starts with the ZIP or OLE2 signature of a workbook; null otherwise.</summary>
    private static string? WorkbookMessage(Stream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        Span<byte> head = stackalloc byte[OleSignature.Length];
        int n = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        head = head[..n];
        if (head.StartsWith(ZipSignature)) return ZipWorkbookMessage;
        if (head.StartsWith(OleSignature)) return OleWorkbookMessage;
        return null;
    }

    private static CsvEncoding DetectEncoding(Stream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        Span<byte> head = stackalloc byte[3];
        int n = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        head = head[..n];
        if (head.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return CsvEncoding.Utf8Bom;
        if (head.StartsWith(new byte[] { 0xFF, 0xFE })) return CsvEncoding.Utf16LE;
        if (head.StartsWith(new byte[] { 0xFE, 0xFF })) return CsvEncoding.Utf16BE;
        return CsvEncoding.Utf8;
    }

    private static string? ValidateUtf8(Stream stream, int bom)
    {
        var decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetDecoder();
        var bytes = new byte[BufferSize];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(BufferSize + 4)];
        stream.Seek(bom, SeekOrigin.Begin);
        long offset = bom;
        while (true)
        {
            int n = stream.Read(bytes, 0, bytes.Length);
            try
            {
                // The decoder carries a sequence split across chunks; flush reports one left unfinished at EOF.
                decoder.GetChars(bytes, 0, n, chars, 0, flush: n == 0);
            }
            catch (DecoderFallbackException)
            {
                return $"Invalid UTF-8 near byte offset {offset}.";
            }
            if (n == 0) return null;
            offset += n;
        }
    }

    private static string? ValidateUtf16(Stream stream, CsvEncoding encoding)
    {
        int bom = BomLength(encoding);
        if ((stream.Length - bom) % 2 != 0) return "UTF-16 data has an odd number of bytes.";
        string Unpaired(long at) => $"Unpaired surrogate in UTF-16 near byte offset {at}.";

        var r = new CsvUnitReader(stream, encoding, bom);
        long highAt = -1;
        while (r.HasUnit)
        {
            long at = r.Pos;
            int unit = r.Peek();
            r.Advance();
            bool isHigh = unit is >= 0xD800 and <= 0xDBFF;
            bool isLow = unit is >= 0xDC00 and <= 0xDFFF;
            if (highAt >= 0)
            {
                if (!isLow) return Unpaired(highAt);
                highAt = -1;
            }
            else if (isLow)
            {
                return Unpaired(at);
            }
            else if (isHigh)
            {
                highAt = at;
            }
        }
        return highAt >= 0 ? Unpaired(highAt) : null;
    }

    private static CsvUnitReader OpenAt(Stream stream, CsvEncoding encoding, long start)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        int bom = BomLength(encoding);
        start = Math.Max(start, bom);
        if (start > stream.Length) throw new ArgumentOutOfRangeException(nameof(start), "Start is past the end of the file.");
        if ((start - bom) % CsvUnitReader.UnitSize(encoding) != 0)
            throw new ArgumentException("Start is not on a code unit boundary.", nameof(start));
        return new CsvUnitReader(stream, encoding, start);
    }

    private static long FieldChars(CsvRecord record)
    {
        long chars = 0;
        foreach (string field in record.Fields) chars += field.Length;
        return chars;
    }

    private static int CountOutsideQuotes(string text, char delimiter)
    {
        int count = 0;
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"') quoted = !quoted;
            else if (!quoted && c == delimiter) count++;
        }
        return count;
    }

    private static void ValidateFormat(CsvFormat format)
    {
        ValidateDelimiter(format.Delimiter);
        if (format.Encoding is CsvEncoding.Utf8 or CsvEncoding.Utf8Bom && format.Delimiter > 0x7F)
            throw new ArgumentException("A UTF-8 delimiter must be ASCII.", nameof(format));
    }

    private static void ValidateDelimiter(char delimiter)
    {
        if (delimiter is '"' or '\r' or '\n' || char.IsSurrogate(delimiter))
            throw new ArgumentException("The delimiter must be a BMP character other than quote, CR or LF.", nameof(delimiter));
    }
}
