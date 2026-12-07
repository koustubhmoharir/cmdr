using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Tui;

/// <summary>
/// The text of a paste as a block of values: tab-separated when the text has a tab, else in the file's delimiter. The text goes through the CSV
/// reader, so a quoted value with a line break is one value, as in the file. Pure.
/// </summary>
internal static class CsvPaste
{
    /// <summary>The message of a paste with no rows.</summary>
    internal const string Empty = "Nothing to paste";

    /// <summary>The message of a paste with a delimiter that is not ASCII and no tab: the reader reads UTF-8 text.</summary>
    internal const string NonAsciiDelimiter = "Paste tab-separated text: this file's delimiter is not ASCII";

    /// <summary>The message of a paste with a value over the reading limit.</summary>
    internal const string TruncatedValue = "The pasted text has a value longer than 32,767 characters.";

    /// <summary>The message of a paste with a row over the field limit.</summary>
    internal const string HiddenFields = "The pasted text has a row with more than 1,000 fields.";

    /// <summary>
    /// Parses the text into rows of values. Returns the rows, or the message to show when the text cannot be pasted (no rows, a delimiter the
    /// reader does not take, a value or a row over the limits, or a malformed record).
    /// </summary>
    /// <param name="text">The text pasted.</param>
    /// <param name="layout">The layout of the file: its delimiter.</param>
    public static (IReadOnlyList<IReadOnlyList<string>>? Rows, string? Error) Parse(string text, CsvLayout layout)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(layout);
        char delimiter = text.Contains('\t') ? '\t' : layout.Delimiter;
        if (delimiter > 0x7F)
        {
            return (null, NonAsciiDelimiter);
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        CsvPage page = CsvFile.ReadRecords(stream, new CsvFormat(CsvEncoding.Utf8, delimiter) { Limits = CsvLayout.Limits }, 0, int.MaxValue);
        var rows = new List<IReadOnlyList<string>>(page.Records.Count);
        foreach (CsvRecord record in page.Records)
        {
            if (record.Error is { } error)
            {
                return (null, $"The pasted text is not well formed: {error}");
            }

            if (record.Truncated.Length > 0)
            {
                return (null, TruncatedValue);
            }

            if (record.HiddenFields > 0)
            {
                return (null, HiddenFields);
            }

            rows.Add(record.Fields);
        }

        return rows.Count == 0 ? (null, Empty) : (rows, null);
    }
}
