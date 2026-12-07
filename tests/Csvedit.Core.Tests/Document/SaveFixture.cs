using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// The base records of a file, as the index holds them: the rows read after the data start, with the first <c>visible</c> of them
/// indexed (the rest are not visible, as while the index scans).
/// </summary>
internal sealed class RecordBase(CsvRecord[] rows, CsvRecord? header, int visible) : IBaseRows
{
    public int RowCount { get; set; } = visible;

    public CsvRecord Record(int row)
    {
        if ((uint)row >= (uint)RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        return rows[row];
    }

    public CsvRecord? Header => header;

    public int MaxFieldCount => rows.Take(RowCount).Select(r => r.Fields.Length + r.HiddenFields).DefaultIfEmpty(0).Max();
}

/// <summary>A file read with a layout, and the save of an overlay over it. Output is decoded with the layout's encoding.</summary>
internal sealed class SaveFixture
{
    public SaveFixture(byte[] source, CsvLayout layout, int visibleRows = int.MaxValue)
    {
        Source = source;
        Layout = layout;
        using var stream = new MemoryStream(source);
        Start = DataStart.Find(stream, layout);
        CsvRecord[] all = CsvFile.ReadRecords(stream, layout.Format, Start.Offset, int.MaxValue).Records.ToArray();
        Rows = all;
        Base = new RecordBase(all, Start.Header, Math.Min(visibleRows, all.Length));
    }

    public byte[] Source { get; }

    public CsvLayout Layout { get; }

    public DataStart Start { get; }

    /// <summary>All data rows of the file.</summary>
    public CsvRecord[] Rows { get; }

    public RecordBase Base { get; }

    public Overlay NewOverlay() => new(Base);

    /// <summary>
    /// Saves the overlay. baseRowCount null means the whole base is indexed (Rows.Length); -1 means the index is still scanning.
    /// baseRecord, when given, is the save's record source (to count the fetches).
    /// </summary>
    public byte[] Save(Overlay overlay, int? baseRowCount = null, Func<int, CsvRecord>? baseRecord = null)
    {
        using var source = new MemoryStream(Source);
        using var target = new MemoryStream();
        DocumentWriter.Write(source, target, Layout, Start, overlay.Capture(), baseRowCount ?? Rows.Length,
            baseRecord ?? (i => Rows[i]));
        return target.ToArray();
    }

    public string SaveText(Overlay overlay, int? baseRowCount = null) => Decode(Save(overlay, baseRowCount), Layout.Encoding);

    /// <summary>The layout of a file: no skipped lines unless given, a header unless HasHeader is false.</summary>
    public static CsvLayout LayoutOf(CsvEncoding encoding = CsvEncoding.Utf8, string newline = "\n", int skip = 0, bool hasHeader = true,
        bool quoteAll = false) =>
        new(',', skip, hasHeader, encoding, newline, quoteAll);

    /// <summary>The bytes of text in an encoding, with its byte order mark when the encoding has one.</summary>
    public static byte[] Bytes(string text, CsvEncoding encoding)
    {
        Encoding e = Of(encoding);
        byte[] body = e.GetBytes(text);
        if (encoding is CsvEncoding.Utf8)
        {
            return body;
        }

        return [.. e.GetPreamble(), .. body];
    }

    /// <summary>The text of bytes in an encoding, without the byte order mark.</summary>
    public static string Decode(byte[] bytes, CsvEncoding encoding)
    {
        int bom = CsvFile.BomLength(encoding);
        return Of(encoding).GetString(bytes, bom, bytes.Length - bom);
    }

    private static Encoding Of(CsvEncoding encoding) => encoding switch
    {
        CsvEncoding.Utf8 => new UTF8Encoding(false),
        CsvEncoding.Utf8Bom => new UTF8Encoding(true),
        CsvEncoding.Utf16LE => Encoding.Unicode,
        CsvEncoding.Utf16BE => Encoding.BigEndianUnicode,
        _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
    };
}
