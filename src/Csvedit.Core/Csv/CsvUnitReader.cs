using System.Runtime.InteropServices;
using System.Text;

namespace Csvedit.Core.Csv;

/// <summary>Reads whole code units of one encoding from a seekable stream through a 64 KB window.</summary>
internal sealed class CsvUnitReader
{
    internal const int Quote = '"', Cr = '\r', Lf = '\n';

    private const int WindowSize = 64 * 1024;
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly Stream _stream;
    private readonly byte[] _window = new byte[WindowSize];
    private readonly bool _bigEndian;
    private readonly bool _nativeChars;   // UTF-16 LE on a little-endian host: the window can be searched as chars
    private long _windowStart = -1;
    private int _windowLength;

    public CsvUnitReader(Stream stream, CsvEncoding encoding, long start)
    {
        _stream = stream;
        Unit = UnitSize(encoding);
        _bigEndian = encoding == CsvEncoding.Utf16BE;
        _nativeChars = Unit == 2 && encoding == CsvEncoding.Utf16LE && BitConverter.IsLittleEndian;
        Length = stream.Length;
        Pos = start;
    }

    /// <summary>Bytes per code unit: 1 for UTF-8, 2 for UTF-16.</summary>
    public int Unit { get; }

    public long Length { get; }

    public long Pos { get; private set; }

    /// <summary>True while a whole code unit remains.</summary>
    public bool HasUnit => Pos + Unit <= Length;

    /// <summary>The field buffer of the record parser; its contents are only meaningful during one record.</summary>
    internal MemoryStream Scratch { get; } = new();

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

    /// <summary>
    /// The bytes from Pos to the end of the window, whole code units only: empty when no unit remains.
    /// The span is valid until the next call that moves or refills the window.
    /// </summary>
    public ReadOnlySpan<byte> Available()
    {
        if (!HasUnit) return default;
        Fill();
        int i = (int)(Pos - _windowStart);
        int n = _windowLength - i;
        return new ReadOnlySpan<byte>(_window, i, n - n % Unit);
    }

    /// <summary>Moves past count bytes that were taken from <see cref="Available"/>; count is a multiple of Unit.</summary>
    public void Consume(int count) => Pos += count;

    /// <summary>
    /// Byte index in span (from <see cref="Available"/>) of the first code unit equal to a, b or c, or -1.
    /// Callers pass code units; for UTF-8 they must be ASCII.
    /// </summary>
    public int IndexOfAny(ReadOnlySpan<byte> span, int a, int b, int c)
    {
        if (Unit == 1) return span.IndexOfAny((byte)a, (byte)b, (byte)c);
        if (_nativeChars)
        {
            int at = MemoryMarshal.Cast<byte, char>(span).IndexOfAny((char)a, (char)b, (char)c);
            return at < 0 ? -1 : at * 2;
        }
        for (int i = 0; i + 1 < span.Length; i += 2)
        {
            int unit = _bigEndian ? span[i] << 8 | span[i + 1] : span[i + 1] << 8 | span[i];
            if (unit == a || unit == b || unit == c) return i;
        }
        return -1;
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
