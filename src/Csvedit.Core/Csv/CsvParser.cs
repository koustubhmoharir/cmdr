namespace Csvedit.Core.Csv;

/// <summary>
/// Record and physical-line parsing over a <see cref="CsvUnitReader"/>. Runs of ordinary code units are found and
/// copied with span searches; quotes, delimiters and terminators are handled one unit at a time. Memory per record is
/// bounded: a value keeps at most the format's limits (CsvLimits.MaxFieldChars by default) chars, and only the first
/// MaxFields of them (CsvLimits.MaxFields by default) fields are kept.
/// </summary>
internal static class CsvParser
{
    private const int Quote = CsvUnitReader.Quote, Cr = CsvUnitReader.Cr, Lf = CsvUnitReader.Lf;

    /// <summary>Reads one RFC 4180 record (lenient) starting at the reader position.</summary>
    public static CsvRecord ReadRecord(CsvUnitReader r, CsvFormat format) =>
        ReadFields(r, format, r.Pos, quoted: true, error: null);

    /// <summary>
    /// Reads one physical line ignoring quotes; the terminator is consumed. The text is cut at the limits'
    /// MaxFieldChars (CsvLimits.MaxFieldChars by default) chars, while the line is read to its terminator however long it is.
    /// </summary>
    public static CsvLine ReadPhysicalLine(CsvUnitReader r, CsvEncoding encoding, MemoryStream sink, CsvReadLimits limits)
    {
        sink.SetLength(0);
        long start = r.Pos;
        int limit = ByteLimit(encoding, limits.MaxFieldChars);
        for (bool more = true; more;)
        {
            ReadOnlySpan<byte> span = r.Available();
            if (span.Length == 0) break;
            int at = r.IndexOfAny(span, Cr, Lf, Lf);
            int run = at < 0 ? span.Length : at;
            Keep(sink, span[..run], limit);
            r.Consume(run);
            more = at < 0;
        }
        int c = r.Peek();
        if (c == Cr)
        {
            r.Advance();
            if (r.Peek() == Lf) r.Advance();
        }
        else if (c == Lf)
        {
            r.Advance();
        }
        string text = Decode(encoding, sink, limits.MaxFieldChars, out bool truncated);
        return new CsvLine(start, r.Pos, text) { Truncated = truncated };
    }

    /// <summary>
    /// Reads the fields of a record from start. With quoted set, quotes are honoured; an unclosed quote or a quoted
    /// value that is too long makes the record malformed, and it is read again from start as a physical line.
    /// </summary>
    private static CsvRecord ReadFields(CsvUnitReader r, CsvFormat format, long start, bool quoted, string? error)
    {
        int delimiter = format.Delimiter;
        var fields = new RecordFields(r.Scratch, format.Encoding, format.Limits);
        while (true)
        {
            fields.StartField(r.Pos);
            if (quoted && r.Peek() == Quote)
            {
                long quoteStart = r.Pos;
                r.Advance();
                for (bool closed = false; !closed;)
                {
                    // The run of ordinary units up to the next quote; it may end at a window boundary and continue.
                    ReadOnlySpan<byte> span = r.Available();
                    if (span.Length == 0) return ReadMalformed(r, format, start, "Unclosed quote");
                    int at = r.IndexOfAny(span, Quote, Quote, Quote);
                    int run = at < 0 ? span.Length : at;
                    if (run > 0)
                    {
                        if (LastUnitIndex(r, quoteStart, run) > format.Limits.MaxQuotedUnits)
                            return ReadMalformed(r, format, start, "Quoted value too long");
                        fields.Keep(span[..run]);
                        r.Consume(run);
                    }
                    if (at < 0) continue;

                    if (IsTooLong(r, quoteStart, format.Limits.MaxQuotedUnits)) return ReadMalformed(r, format, start, "Quoted value too long");
                    r.Advance();
                    if (r.Peek() == Quote)
                    {
                        if (fields.HasRoom) r.Advance(fields.Sink);
                        else r.Advance();
                    }
                    else
                    {
                        closed = true;
                    }
                }
                int after = r.Peek();
                if (after >= 0 && after != delimiter && after != Cr && after != Lf)
                    error ??= "Unexpected character after closing quote";
            }
            for (bool more = true; more;)
            {
                ReadOnlySpan<byte> span = r.Available();
                if (span.Length == 0) break;
                int at = r.IndexOfAny(span, delimiter, Cr, Lf);
                int run = at < 0 ? span.Length : at;
                if (run > 0)
                {
                    fields.Keep(span[..run]);
                    r.Consume(run);
                }
                more = at < 0;
            }
            fields.EndField(r.Pos);

            int next = r.Peek();
            if (next == delimiter)
            {
                r.Advance();
                continue;
            }
            long terminatorStart = r.Pos;
            if (next == Cr)
            {
                r.Advance();
                if (r.Peek() == Lf) r.Advance();
            }
            else if (next == Lf)
            {
                r.Advance();
            }
            return fields.ToRecord(start, r.Pos, (int)(r.Pos - terminatorStart), error);
        }
    }

    /// <summary>Re-reads a malformed record from start as one physical line, split naively on the delimiter.</summary>
    private static CsvRecord ReadMalformed(CsvUnitReader r, CsvFormat format, long start, string error)
    {
        r.Seek(start);
        return ReadFields(r, format, start, quoted: false, error);
    }

    private static bool IsTooLong(CsvUnitReader r, long quoteStart, int maxQuotedUnits) => (r.Pos - quoteStart) / r.Unit > maxQuotedUnits;

    /// <summary>The unit index, counted from quoteStart, of the last of the next run bytes.</summary>
    private static long LastUnitIndex(CsvUnitReader r, long quoteStart, int runBytes) =>
        (r.Pos - quoteStart) / r.Unit + runBytes / r.Unit - 1;

    /// <summary>Bytes a value may keep in its buffer: one char more than maxFieldChars at the widest the encoding takes.</summary>
    private static int ByteLimit(CsvEncoding encoding, int maxFieldChars)
    {
        long bytes = (long)(maxFieldChars + 1) * (CsvUnitReader.UnitSize(encoding) == 2 ? 2 : 3);
        return (int)Math.Min(bytes, int.MaxValue);
    }

    /// <summary>Appends bytes to the sink while it holds fewer than limit bytes; the rest is dropped.</summary>
    private static void Keep(MemoryStream sink, ReadOnlySpan<byte> bytes, int limit)
    {
        int room = limit - (int)sink.Length;
        if (room > 0) sink.Write(bytes[..Math.Min(room, bytes.Length)]);
    }

    /// <summary>
    /// Decodes the kept bytes. A value longer than MaxFieldChars chars is cut there, or one char earlier when that
    /// would leave a high surrogate at the end; truncated tells whether it was cut.
    /// </summary>
    private static string Decode(CsvEncoding encoding, MemoryStream sink, int maxFieldChars, out bool truncated)
    {
        string value = CsvUnitReader.TextEncoding(encoding).GetString(sink.GetBuffer(), 0, (int)sink.Length);
        truncated = value.Length > maxFieldChars;
        if (!truncated) return value;
        int n = maxFieldChars;
        if (char.IsHighSurrogate(value[n - 1])) n--;
        return value[..n];
    }

    /// <summary>The fields of the record being read. Only the first MaxFields are decoded and kept; the rest are counted.</summary>
    private sealed class RecordFields
    {
        private readonly CsvEncoding _encoding;
        private readonly CsvReadLimits _limits;
        private readonly List<string> _values = new();
        private readonly List<CsvFieldSpan> _spans = new();
        private List<int>? _truncated;
        private int _started;
        private int _limit;
        private long _start;

        public RecordFields(MemoryStream sink, CsvEncoding encoding, CsvReadLimits limits)
        {
            Sink = sink;
            _encoding = encoding;
            _limits = limits;
        }

        /// <summary>The buffer of the current field; its contents are only meaningful until the field ends.</summary>
        public MemoryStream Sink { get; }

        /// <summary>True while the current field may keep more bytes.</summary>
        public bool HasRoom => Sink.Length < _limit;

        public void StartField(long at)
        {
            Sink.SetLength(0);
            _start = at;
            _started++;
            _limit = _started <= _limits.MaxFields ? ByteLimit(_encoding, _limits.MaxFieldChars) : 0;
        }

        public void Keep(ReadOnlySpan<byte> bytes) => CsvParser.Keep(Sink, bytes, _limit);

        public void EndField(long end)
        {
            if (_started > _limits.MaxFields) return;
            string value = Decode(_encoding, Sink, _limits.MaxFieldChars, out bool truncated);
            if (truncated) (_truncated ??= new()).Add(_values.Count);
            _values.Add(value);
            _spans.Add(new CsvFieldSpan(_start, end));
        }

        public CsvRecord ToRecord(long start, long end, int terminatorLength, string? error) =>
            new(start, end, terminatorLength, _values.ToArray(), error)
            {
                Spans = _spans.ToArray(),
                Truncated = _truncated?.ToArray() ?? [],
                HiddenFields = _started - _values.Count,
            };
    }
}
