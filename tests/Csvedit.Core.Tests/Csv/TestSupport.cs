using System.Text;
using Csvedit.Core.Csv;
using Shared.Core;

namespace Csvedit.Core.Tests.Csv;

internal static class TestCsv
{
    /// <summary>The compiled pattern for a non-empty text; regex false searches the text literally.</summary>
    public static SearchPattern Pattern(string text, bool caseSensitive = true, bool regex = false) =>
        SearchPattern.Create(new SearchQuery(text, caseSensitive, WholeWord: false, Regex: regex), out _)!;

    public static Encoding TextOf(CsvEncoding encoding) => encoding switch
    {
        CsvEncoding.Utf16LE => Encoding.Unicode,
        CsvEncoding.Utf16BE => Encoding.BigEndianUnicode,
        _ => new UTF8Encoding(false),
    };

    /// <summary>Encodes text with the BOM the encoding implies.</summary>
    public static byte[] Bytes(string text, CsvEncoding encoding)
    {
        byte[] body = TextOf(encoding).GetBytes(text);
        byte[] bom = encoding switch
        {
            CsvEncoding.Utf8Bom => new byte[] { 0xEF, 0xBB, 0xBF },
            CsvEncoding.Utf16LE => new byte[] { 0xFF, 0xFE },
            CsvEncoding.Utf16BE => new byte[] { 0xFE, 0xFF },
            _ => Array.Empty<byte>(),
        };
        return bom.Concat(body).ToArray();
    }

    /// <summary>Byte offset just after the given text prefix, counting the BOM.</summary>
    public static long Offset(CsvEncoding encoding, string prefix) =>
        CsvFile.BomLength(encoding) + TextOf(encoding).GetByteCount(prefix);

    public static string Decode(byte[] bytes, CsvEncoding encoding) =>
        TextOf(encoding).GetString(bytes, CsvFile.BomLength(encoding), bytes.Length - CsvFile.BomLength(encoding));

    public static CsvFormat Format(CsvEncoding encoding, char delimiter = ',') => new(encoding, delimiter);

    public static MemoryStream Stream(string text, CsvEncoding encoding) => new(Bytes(text, encoding));

    public static CsvPage ReadAll(string text, CsvEncoding encoding, char delimiter = ',') =>
        CsvFile.ReadRecords(Stream(text, encoding), Format(encoding, delimiter), 0, int.MaxValue);

    public static string[][] Fields(CsvPage page) => page.Records.Select(r => r.Fields).ToArray();
}

/// <summary>A temporary file that is deleted when disposed.</summary>
internal sealed class TempCsv : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "csvedit-" + Guid.NewGuid().ToString("N") + ".csv");

    public TempCsv(byte[] content) => File.WriteAllBytes(Path, content);

    public byte[] ReadAll() => File.ReadAllBytes(Path);

    public void Dispose()
    {
        if (File.Exists(Path)) File.Delete(Path);
    }
}
