using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// Where the data rows begin. <see cref="SkippedEnd"/> is the end of the last skipped physical line (the BOM length when nothing is
/// skipped). <see cref="Header"/> is the first record after the skipped lines when the layout has a header, else null, and
/// <see cref="Offset"/> is where the data rows start: the end of the header, or <see cref="SkippedEnd"/> without one.
/// </summary>
public sealed record DataStart(long SkippedEnd, CsvRecord? Header, long Offset)
{
    /// <summary>
    /// Finds the start of the data in a stream read with the layout's encoding and format. Reading is bounded by the layout's limits.
    /// </summary>
    /// <exception cref="IOException">The stream cannot be read.</exception>
    public static DataStart Find(Stream stream, CsvLayout layout)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(layout);

        long skippedEnd = Math.Min(CsvFile.BomLength(layout.Encoding), stream.Length);
        if (layout.SkipLines > 0)
        {
            var lines = CsvFile.ReadLines(stream, layout.Encoding, 0, layout.SkipLines, CsvLayout.Limits);
            // A file with fewer lines than SkipLines has no data: everything is skipped.
            skippedEnd = lines.Count < layout.SkipLines ? stream.Length : lines[^1].End;
        }

        if (!layout.HasHeader) return new DataStart(skippedEnd, null, skippedEnd);

        var page = CsvFile.ReadRecords(stream, layout.Format, skippedEnd, 1);
        if (page.Records.Count == 0) return new DataStart(skippedEnd, null, skippedEnd);

        CsvRecord header = page.Records[0];
        return new DataStart(skippedEnd, header, header.End);
    }
}
