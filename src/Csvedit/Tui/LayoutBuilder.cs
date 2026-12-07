using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Tui;

/// <summary>
/// Builds the full layout of a file from the three choices of the Layout dialog (the delimiter, the lines to skip and the header) and what was
/// detected (the encoding and the newline). The quoting style is detected again with the chosen delimiter, over the first
/// <see cref="SampledRecords"/> records after the skipped lines and the header, as the guess detects it over the first records.
/// </summary>
internal static class LayoutBuilder
{
    /// <summary>The records sampled for the quoting style.</summary>
    internal const int SampledRecords = 100;

    /// <summary>The layout of the file at <paramref name="path"/> with the choices.</summary>
    /// <param name="path">The file.</param>
    /// <param name="detected">The layout the guess detected: its encoding and newline are kept.</param>
    /// <param name="delimiter">The delimiter chosen.</param>
    /// <param name="skipLines">The lines skipped before the data.</param>
    /// <param name="hasHeader">Whether the first record after the skipped lines is a header.</param>
    /// <exception cref="ArgumentException">The choices are not a valid layout (see <see cref="CsvLayout"/>).</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static CsvLayout Build(string path, CsvLayout detected, char delimiter, int skipLines, bool hasHeader)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Build(stream, detected, delimiter, skipLines, hasHeader);
    }

    /// <summary>The layout of the stream with the choices. See <see cref="Build(string, CsvLayout, char, int, bool)"/>.</summary>
    /// <param name="stream">The file's content.</param>
    /// <param name="detected">The layout the guess detected: its encoding and newline are kept.</param>
    /// <param name="delimiter">The delimiter chosen.</param>
    /// <param name="skipLines">The lines skipped before the data.</param>
    /// <param name="hasHeader">Whether the first record after the skipped lines is a header.</param>
    /// <exception cref="ArgumentException">The choices are not a valid layout (see <see cref="CsvLayout"/>).</exception>
    /// <exception cref="IOException">The stream cannot be read.</exception>
    public static CsvLayout Build(Stream stream, CsvLayout detected, char delimiter, int skipLines, bool hasHeader)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(detected);

        var plain = new CsvLayout(delimiter, skipLines, hasHeader, detected.Encoding, detected.Newline, false);
        long start = DataStart.Find(stream, plain).Offset;
        IReadOnlyList<CsvRecord> sample = CsvFile.ReadRecords(stream, plain.Format, start, SampledRecords).Records;
        return plain with { QuoteAll = CsvFile.DetectQuoteAll(stream, plain.Format, sample) };
    }

    /// <summary>
    /// The reason a delimiter cannot be used with the encoding, or null when it can: a character other than quote, CR or LF, and an ASCII
    /// character for UTF-8 (see <see cref="CsvLayout"/>).
    /// </summary>
    /// <param name="delimiter">The delimiter typed.</param>
    /// <param name="encoding">The file's encoding.</param>
    public static string? DelimiterProblem(char delimiter, CsvEncoding encoding)
    {
        try
        {
            _ = new CsvLayout(delimiter, 0, true, encoding, "\n", false);
            return null;
        }
        catch (ArgumentException)
        {
            return encoding is CsvEncoding.Utf8 or CsvEncoding.Utf8Bom && delimiter > 0x7F
                ? "A UTF-8 file needs an ASCII delimiter."
                : "Type a character other than quote, CR or LF.";
        }
    }
}
