// Copy of the original CsvUnitReader (before record-parser optimisation), kept as the reference for differential tests.
using System.Text;

namespace Csvedit.Core.Csv;

/// <summary>Reads whole code units of one encoding from a seekable stream through a 64 KB window.</summary>
internal sealed class ReferenceUnitReader
{
    internal const int Quote = '"', Cr = '\r', Lf = '\n';

    private const int WindowSize = 64 * 1024;
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream _stream;
    private readonly byte[] _window = new byte[WindowSize];
    private readonly bool _bigEndian;
    private long _windowStart = -1;
    private int _windowLength;

    public ReferenceUnitReader(Stream stream, CsvEncoding encoding, long start)
    {
        _stream = stream;
        Unit = UnitSize(encoding);
        _bigEndian = encoding == CsvEncoding.Utf16BE;
        Length = stream.Length;
        Pos = start;
    }

    /// <summary>Bytes per code unit: 1 for UTF-8, 2 for UTF-16.</summary>
    public int Unit { get; }

    public long Length { get; }

    public long Pos { get; private set; }

    /// <summary>True while a whole code unit remains.</summary>
    public bool HasUnit => Pos + Unit <= Length;

    public static int UnitSize(CsvEncoding encoding) => encoding is CsvEncoding.Utf16LE or CsvEncoding.Utf16BE ? 2 : 1;

    public static Encoding TextEncoding(CsvEncoding encoding) => encoding switch
    {
        CsvEncoding.Utf16LE => Encoding.Unicode,
        CsvEncoding.Utf16BE => Encoding.BigEndianUnicode,
        _ => Utf8,
    };

    /// <summary>The code unit at Pos as a number, or -1 when no whole code unit remains.</summary>
    public int Peek()
    {
        if (!HasUnit) return -1;
        Fill();
        int i = (int)(Pos - _windowStart);
        if (Unit == 1) return _window[i];
        return _bigEndian ? _window[i] << 8 | _window[i + 1] : _window[i + 1] << 8 | _window[i];
    }

    /// <summary>Moves past the current code unit, copying its bytes to sink when given.</summary>
    public void Advance(MemoryStream? sink = null)
    {
        if (sink != null)
        {
            Fill();
            sink.Write(_window, (int)(Pos - _windowStart), Unit);
        }
        Pos += Unit;
    }

    public void Seek(long position) => Pos = position;

    private void Fill()
    {
        if (Pos >= _windowStart && Pos + Unit <= _windowStart + _windowLength) return;
        _stream.Seek(Pos, SeekOrigin.Begin);
        _windowStart = Pos;
        _windowLength = 0;
        int n;
        while (_windowLength < WindowSize && (n = _stream.Read(_window, _windowLength, WindowSize - _windowLength)) > 0)
            _windowLength += n;
    }
}
