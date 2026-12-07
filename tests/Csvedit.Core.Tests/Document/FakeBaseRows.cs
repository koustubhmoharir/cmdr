using System.Text;
using Csvedit.Core.Csv;
using Csvedit.Core.Document;

namespace Csvedit.Core.Tests.Document;

/// <summary>
/// An in-memory <see cref="IBaseRows"/> over CSV text read with <see cref="CsvFile.ReadRecords"/>, so truncated, hidden-field and
/// malformed records are the reader's own. <see cref="RowCount"/> can be set below the data to simulate the growing index.
/// </summary>
internal sealed class FakeBaseRows : IBaseRows
{
    private readonly CsvRecord[] _data;
    private readonly CsvRecord? _header;

    public FakeBaseRows(string csv, CsvFormat format, bool hasHeader = true)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        CsvRecord[] all = CsvFile.ReadRecords(stream, format, 0, int.MaxValue).Records.ToArray();
        _header = hasHeader ? all[0] : null;
        _data = hasHeader ? all[1..] : all;
        RowCount = _data.Length;
    }

    /// <summary>Rows indexed so far; the records past it are not visible.</summary>
    public int RowCount { get; set; }

    public CsvRecord Record(int row)
    {
        if (row < 0 || row >= RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(row));
        }

        return _data[row];
    }

    public CsvRecord? Header => _header;

    /// <summary>The largest field count of the visible rows, hidden fields included.</summary>
    public int MaxFieldCount
    {
        get
        {
            int max = 0;
            for (int i = 0; i < RowCount; i++)
            {
                max = Math.Max(max, _data[i].Fields.Length + _data[i].HiddenFields);
            }

            return max;
        }
    }
}

/// <summary>Shared builders and oracles for the overlay tests.</summary>
internal static class OverlayTestSupport
{
    /// <summary>Limits small enough that values are truncated at 5 characters and records keep 3 fields.</summary>
    public static CsvFormat SmallLimits => new(CsvEncoding.Utf8, ',') { Limits = new CsvReadLimits(5, 3, 1000) };

    /// <summary>
    /// The messy file: a header, a clean row, a row with a value truncated at 5 characters ("Lyon, FR"), a row with 2 hidden fields,
    /// a clean row, and a malformed row (an unclosed quote) at the end.
    /// </summary>
    public const string MessyCsv = "id,name,city\n1,ann,Paris\n2,bob,\"Lyon, FR\"\n3,carla,Rome,extra,more\n4,dan,Oslo\n5,\"unclosed,x\n";

    public static Overlay Messy(out FakeBaseRows baseRows)
    {
        baseRows = new FakeBaseRows(MessyCsv, SmallLimits);
        return new Overlay(baseRows);
    }

    /// <summary>A file with rows r0..r(n-1): header "k,v", row i is "ri,vi".</summary>
    public static Overlay Simple(int rows, out FakeBaseRows baseRows)
    {
        string csv = "k,v\n" + string.Concat(Enumerable.Range(0, rows).Select(i => $"r{i},v{i}\n"));
        baseRows = new FakeBaseRows(csv, new CsvFormat(CsvEncoding.Utf8, ','));
        return new Overlay(baseRows);
    }

    /// <summary>The first field of every row of the document.</summary>
    public static List<string> Col0(Overlay overlay) =>
        Enumerable.Range(0, overlay.RowCount).Select(r => overlay.Fields(r)[0]).ToList();

    /// <summary>Every row of the document as one string (fields joined by a unit separator).</summary>
    public static List<string> Rows(Overlay overlay) =>
        Enumerable.Range(0, overlay.RowCount).Select(r => string.Join("\u001f", overlay.Fields(r))).ToList();
}
