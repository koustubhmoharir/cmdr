// Copy of the original CsvParser (before record-parser optimisation), kept as the reference for differential tests.
using System.Text;

namespace Csvedit.Core.Csv;

/// <summary>Record and physical-line parsing over a <see cref="ReferenceUnitReader"/>.</summary>
internal static class ReferenceParser
{
    /// <summary>Longer records are not parsed as quoted records; they are shown as physical lines.</summary>
    internal const int MaxRecordUnits = 1_048_576;

    private const int Quote = ReferenceUnitReader.Quote, Cr = ReferenceUnitReader.Cr, Lf = ReferenceUnitReader.Lf;

    /// <summary>Reads one RFC 4180 record (lenient) starting at the reader position.</summary>
    public static CsvRecord ReadRecord(ReferenceUnitReader r, CsvFormat format)
    {
        long start = r.Pos;
        int delimiter = format.Delimiter;
        var fields = new List<string>();
        var sink = new MemoryStream();
        string? error = null;
        while (true)
        {
            sink.SetLength(0);
            if (r.Peek() == Quote)
            {
                r.Advance();
                for (bool closed = false; !closed;)
                {
                    int c = r.Peek();
                    if (c < 0) return ReadMalformed(r, format, start, "Unclosed quote");
                    if (IsTooLong(r, start)) return ReadMalformed(r, format, start, "Record too long");
                    if (c != Quote)
                    {
                        r.Advance(sink);
                        continue;
                    }
                    r.Advance();
                    if (r.Peek() == Quote) r.Advance(sink);
                    else closed = true;
                }
                int after = r.Peek();
                if (after >= 0 && after != delimiter && after != Cr && after != Lf)
                    error ??= "Unexpected character after closing quote";
            }
            for (int c = r.Peek(); c >= 0 && c != delimiter && c != Cr && c != Lf; c = r.Peek())
            {
                if (IsTooLong(r, start)) return ReadMalformed(r, format, start, "Record too long");
                r.Advance(sink);
            }
            fields.Add(Decode(format.Encoding, sink));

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
            return new CsvRecord(start, r.Pos, (int)(r.Pos - terminatorStart), fields.ToArray(), error);
        }
    }

    /// <summary>
    /// Reads one physical line ignoring quotes; the terminator is consumed and its byte length returned.
    /// A line longer than MaxRecordUnits is cut there without a terminator; the rest is read as the next line.
    /// </summary>
    public static (string Text, int TerminatorLength) ReadPhysicalLine(ReferenceUnitReader r, CsvEncoding encoding, MemoryStream sink)
    {
        sink.SetLength(0);
        long start = r.Pos;
        int c;
        while ((c = r.Peek()) >= 0 && c != Cr && c != Lf)
        {
            if ((r.Pos - start) / r.Unit >= MaxRecordUnits) return (Decode(encoding, sink), 0);
            r.Advance(sink);
        }
        long terminatorStart = r.Pos;
        if (c == Cr)
        {
            r.Advance();
            if (r.Peek() == Lf) r.Advance();
        }
        else if (c == Lf)
        {
            r.Advance();
        }
        return (Decode(encoding, sink), (int)(r.Pos - terminatorStart));
    }

    private static bool IsTooLong(ReferenceUnitReader r, long start) => (r.Pos - start) / r.Unit > MaxRecordUnits;

    /// <summary>Re-reads a malformed record as one physical line, split naively on the delimiter.</summary>
    private static CsvRecord ReadMalformed(ReferenceUnitReader r, CsvFormat format, long start, string error)
    {
        r.Seek(start);
        var (text, terminatorLength) = ReadPhysicalLine(r, format.Encoding, new MemoryStream());
        return new CsvRecord(start, r.Pos, terminatorLength, text.Split((char)format.Delimiter), error);
    }

    private static string Decode(CsvEncoding encoding, MemoryStream sink) =>
        ReferenceUnitReader.TextEncoding(encoding).GetString(sink.GetBuffer(), 0, (int)sink.Length);
}
