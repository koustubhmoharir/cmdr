using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// The guessed layout of a file. <see cref="Error"/> is non-null when the file cannot be opened as CSV at all (invalid UTF-8,
/// a workbook); then <see cref="Layout"/> is null. Otherwise <see cref="Accepted"/> is true when the guess opens the file
/// without a dialog, and <see cref="Reason"/> says why it does not when it is false.
/// </summary>
public sealed record LayoutGuessResult(CsvLayout? Layout, bool Accepted, string? Reason, string? Error);

/// <summary>
/// Guesses a file's layout from its first bytes: the encoding (and whether the file is a CSV at all), the delimiter, the
/// newline and the quoting. Reads bounded amounts (20 lines, 100 records), whatever the file's size.
/// </summary>
public static class LayoutGuess
{
    /// <summary>The largest file opened without the Layout dialog's question: 64 MiB. Larger files are not auto-accepted.</summary>
    public const long MaxAutoOpenBytes = 64L * 1024 * 1024;

    private const int SuggestedLines = 20;
    private const int SampledRecords = 100;

    /// <summary>
    /// Guesses the layout of the stream. The stream may be any seekable stream; it is read from wherever it needs to be.
    /// The first problem found decides the reason, in this order: size, a malformed record, then field counts.
    /// </summary>
    /// <param name="stream">The file's content.</param>
    /// <param name="fileName">The file's name; its extension .tsv or .tab (any case) suggests a tab delimiter.</param>
    public static LayoutGuessResult Guess(Stream stream, string fileName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(fileName);

        CsvEncodingCheck check = CsvFile.DetectAndValidate(stream);
        if (check.Error is not null) return new LayoutGuessResult(null, false, null, check.Error);

        CsvEncoding encoding = check.Encoding;
        bool tabName = IsTabName(fileName);

        // An empty file (no bytes, or only a byte order mark) has no records to guess from.
        if (stream.Length == CsvFile.BomLength(encoding))
        {
            var empty = new CsvLayout(tabName ? '\t' : ',', 0, true, encoding, Environment.NewLine, false);
            return new LayoutGuessResult(empty, true, null, null);
        }

        char delimiter = tabName
            ? '\t'
            : CsvFile.SuggestDelimiter(CsvFile.ReadLines(stream, encoding, 0, SuggestedLines, CsvLayout.Limits));
        string newline = CsvFile.DetectNewline(stream, encoding);

        var layout = new CsvLayout(delimiter, 0, true, encoding, newline, false);
        CsvFormat format = layout.Format;
        IReadOnlyList<CsvRecord> records = CsvFile.ReadRecords(stream, format, 0, SampledRecords).Records;
        layout = layout with { QuoteAll = CsvFile.DetectQuoteAll(stream, format, records) };

        string? reason = Problem(stream.Length, records);
        return new LayoutGuessResult(layout, reason is null, reason, null);
    }

    /// <summary>
    /// The reason for the Layout dialog, as "Rows 1–k have a fields, row k+1 has b fields." (see <see cref="FieldCountReason"/>), or
    /// null when nothing is wrong.
    /// </summary>
    private static string? Problem(long length, IReadOnlyList<CsvRecord> records)
    {
        if (length > MaxAutoOpenBytes) return "The file is larger than 64 MB.";

        for (int i = 0; i < records.Count; i++)
        {
            if (records[i].Error is { } error) return $"Row {i + 1} is malformed: {error}.";
        }

        if (records.Count == 0) return null;
        int first = FieldCount(records[0]);
        for (int i = 1; i < records.Count; i++)
        {
            int count = FieldCount(records[i]);
            if (count != first) return FieldCountReason(first, i, count);
        }
        return null;
    }

    /// <summary>
    /// The field-count reason: rows 1 to <paramref name="rowsBefore"/> have <paramref name="first"/> fields, and the next row has
    /// <paramref name="changed"/>. Counts are written with their noun ("1 field", "9 fields"); a single row reads "Row 1 has".
    /// </summary>
    internal static string FieldCountReason(int first, int rowsBefore, int changed)
    {
        string head = rowsBefore == 1
            ? $"Row 1 has {CountOf(first)}"
            : $"Rows 1–{rowsBefore} have {CountOf(first)}";
        return $"{head}, row {rowsBefore + 1} has {CountOf(changed)}.";
    }

    private static string CountOf(int fields) => fields == 1 ? "1 field" : $"{fields} fields";

    private static int FieldCount(CsvRecord record) => record.Fields.Length + record.HiddenFields;

    private static bool IsTabName(string fileName)
    {
        string extension = Path.GetExtension(fileName);
        return extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tab", StringComparison.OrdinalIgnoreCase);
    }
}
