using Csvedit.Core.Csv;

namespace Csvedit.Core.Document;

/// <summary>
/// Writes a document: the base bytes seen through a captured overlay. Every untouched byte is copied (<see cref="CsvFile.ReplaceRanges(Stream, Stream, CsvFormat, IReadOnlyList{CsvRangeEdit}, string)"/>
/// with the <see cref="SavePlan"/> edits); memory is bounded whatever the edits are. Works only on the capture and the
/// base streams, never on the live overlay, so it may run on a background thread. With an empty overlay it writes the source bytes.
/// </summary>
public static class DocumentWriter
{
    /// <summary>Writes the document to <paramref name="target"/>. See <see cref="SavePlan.Build"/> for the parameters.</summary>
    /// <exception cref="ArgumentException">The plan does not fit the base (see <see cref="SavePlan.Build"/>).</exception>
    /// <exception cref="IOException">The source changed while it was read, or a stream failed.</exception>
    public static CsvRangesResult Write(Stream source, Stream target, CsvLayout layout, DataStart start, OverlayCapture overlay,
        int baseRowCount, Func<int, CsvRecord> baseRecord)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(overlay);
        ArgumentNullException.ThrowIfNull(baseRecord);

        var edits = SavePlan.Build(overlay, start, start.Header, baseRowCount, baseRecord, source.Length, layout.Newline,
            CsvFile.BomLength(layout.Encoding));
        return CsvFile.ReplaceRanges(source, target, layout.Format, edits, layout.Newline);
    }
}
