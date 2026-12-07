using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// How a CSV file is read: the delimiter, the physical lines skipped before the data, whether the first record after them is a
/// header, and what was detected and not chosen (encoding, newline, quoting). <see cref="Format"/> is the reading format with
/// csvedit's limits (<see cref="Limits"/>).
/// </summary>
/// <exception cref="ArgumentOutOfRangeException">SkipLines is negative.</exception>
/// <exception cref="ArgumentException">
/// Newline is not CRLF, LF or CR; Delimiter is a quote, CR, LF or surrogate; or Delimiter is not ASCII with a UTF-8 encoding.
/// </exception>
public sealed record CsvLayout(char Delimiter, int SkipLines, bool HasHeader, CsvEncoding Encoding, string Newline, bool QuoteAll)
{
    /// <summary>csvedit's reading limits: 32,767 characters per value, 1,000 fields per record, 1 MiB per quoted value.</summary>
    public static CsvReadLimits Limits { get; } = new(CsvLimits.MaxFieldChars, 1_000, CsvLimits.MaxQuotedUnits);

    /// <summary>The reading format of this layout, with <see cref="Limits"/> and <see cref="QuoteAll"/>.</summary>
    public CsvFormat Format => new(Encoding, Delimiter) { Limits = Limits, QuoteAll = QuoteAll };

    /// <summary>The lines skipped before the data; never negative.</summary>
    public int SkipLines { get; init; } = SkipLines >= 0 ? SkipLines : throw new ArgumentOutOfRangeException(nameof(SkipLines));

    /// <summary>The line break the file is written with: "\r\n", "\n" or "\r".</summary>
    public string Newline { get; init; } = Newline is "\r\n" or "\n" or "\r"
        ? Newline
        : throw new ArgumentException("Newline must be CRLF, LF or CR.", nameof(Newline));

    /// <summary>The field delimiter, checked against the encoding (see <see cref="IsDelimiterAllowed"/>).</summary>
    public char Delimiter { get; init; } = CheckDelimiter(Delimiter, Encoding);

    /// <summary>Whether a delimiter may be used at all: a BMP character other than quote, CR or LF.</summary>
    internal static bool IsDelimiterAllowed(char delimiter) =>
        delimiter is not ('"' or '\r' or '\n') && !char.IsSurrogate(delimiter);

    // The rules of CsvFile's private ValidateFormat, mirrored because they are not reachable from here.
    private static char CheckDelimiter(char delimiter, CsvEncoding encoding)
    {
        if (!IsDelimiterAllowed(delimiter))
            throw new ArgumentException("The delimiter must be a BMP character other than quote, CR or LF.", nameof(Delimiter));
        if (encoding is CsvEncoding.Utf8 or CsvEncoding.Utf8Bom && delimiter > 0x7F)
            throw new ArgumentException("A UTF-8 delimiter must be ASCII.", nameof(Delimiter));
        return delimiter;
    }
}
