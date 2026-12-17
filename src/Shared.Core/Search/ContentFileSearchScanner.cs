using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace Shared.Core;

/// <summary>Fills a span with the next units of a file, or of its decoded text. It returns the count, which is 0 only at the end.</summary>
/// <typeparam name="T">A byte, for UTF-8 bytes, or a char, for decoded UTF-16.</typeparam>
/// <param name="destination">The span to fill.</param>
internal delegate int ContentFill<T>(Span<T> destination);

/// <summary>
/// Searches the units of one file, bytes or chars, chunk by chunk. A chunk is appended to the units that are carried over,
/// and only the lines that end inside the buffer are searched, so a line is always whole. The prefilter's candidates are
/// searched inside the complete lines; each candidate line is decoded (for bytes) and matched.
/// </summary>
/// <typeparam name="T">A byte or a char.</typeparam>
/// <remarks>
/// <para>
/// Carried units never hold a line break: every break in the buffer is passed when its chunk is read, so the search for a
/// break is limited to the new units. That keeps the cost linear when one line is much longer than a chunk.
/// </para>
/// <para>
/// Line numbers are the number of the line at the buffer's first unit plus the breaks counted since, so the skipped text is
/// counted with a vectorized count and never decoded.
/// </para>
/// </remarks>
internal sealed class ContentFileSearchScanner<T> where T : unmanaged, IEquatable<T>
{
    private readonly ContentFill<T> _fill;
    private readonly int _chunkUnits;
    private readonly T _newline;
    private readonly bool _detectNul;
    private readonly int _skip;
    private readonly SearchPattern _pattern;
    private readonly ContentPrefilter _prefilter;
    private readonly int _maxLines;
    private readonly int _maxLineUnits;
    private readonly CancellationToken _cancellationToken;
    private readonly List<ContentLine> _lines = new();

    private T[] _buffer;
    private int _start;
    private int _end;
    private int _lineNumber = 1;
    private char[]? _decoded;
    private bool _stoppedAtMaxLines;
    private bool _stoppedAtNul;
    private bool _timedOut;
    private bool _stoppedAtLongLine;

    /// <summary>Creates a scanner for one file. Nothing is read until <see cref="Run"/>.</summary>
    /// <param name="fill">Supplies the units of the file in order.</param>
    /// <param name="chunkUnits">How many units one fill asks for.</param>
    /// <param name="newline">The line break unit: <c>\n</c> in the same kind of unit.</param>
    /// <param name="detectNul">Whether a NUL unit marks the file as binary (first chunk) or ends it (later chunk).</param>
    /// <param name="skip">The units at the start that are not text, such as a byte order mark.</param>
    /// <param name="pattern">The matcher.</param>
    /// <param name="prefilter">The candidate finder.</param>
    /// <param name="maxLines">The most matching lines to keep.</param>
    /// <param name="maxLineUnits">The longest line that is searched. A longer one ends the search before it.</param>
    /// <param name="cancellationToken">Checked before each chunk.</param>
    public ContentFileSearchScanner(
        ContentFill<T> fill,
        int chunkUnits,
        T newline,
        bool detectNul,
        int skip,
        SearchPattern pattern,
        ContentPrefilter prefilter,
        int maxLines,
        int maxLineUnits,
        CancellationToken cancellationToken)
    {
        _fill = fill;
        _chunkUnits = chunkUnits;
        _newline = newline;
        _detectNul = detectNul;
        _skip = skip;
        _pattern = pattern;
        _prefilter = prefilter;
        _maxLines = maxLines;
        _maxLineUnits = maxLineUnits;
        _cancellationToken = cancellationToken;
        _buffer = ArrayPool<T>.Shared.Rent(chunkUnits);
    }

    /// <summary>Searches the whole file and returns the result. A scanner runs once.</summary>
    /// <exception cref="OperationCanceledException">The cancellation token was cancelled.</exception>
    public ContentFileResult Run()
    {
        try
        {
            return RunChunks();
        }
        finally
        {
            ArrayPool<T>.Shared.Return(_buffer);
            if (_decoded is not null)
            {
                ArrayPool<char>.Shared.Return(_decoded);
            }
        }
    }

    /// <summary>Reads chunks until the file ends or a stop condition holds, searching the complete lines of each.</summary>
    private ContentFileResult RunChunks()
    {
        bool first = true;
        while (true)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            int oldEnd = _end;
            EnsureCapacity(oldEnd + _chunkUnits);
            int got = _fill(_buffer.AsSpan(oldEnd, _chunkUnits));
            _end = oldEnd + got;
            bool atEnd = got == 0;

            if (_detectNul && got > 0)
            {
                int nul = _buffer.AsSpan(oldEnd, got).IndexOf(default(T));
                if (nul >= 0)
                {
                    if (first)
                    {
                        return new ContentFileResult(true, Array.Empty<ContentLine>(), false, false, false, false);
                    }

                    _end = oldEnd + nul;
                    _stoppedAtNul = true;
                    atEnd = true;
                }
            }

            if (first)
            {
                _start = Math.Min(_skip, _end);
                first = false;
            }

            // The lines to search end at a break in the new units, or at the end of the file.
            int limit;
            if (atEnd && !_stoppedAtNul)
            {
                limit = _end;
            }
            else
            {
                int last = _buffer.AsSpan(oldEnd, _end - oldEnd).LastIndexOf(_newline);
                limit = last < 0 ? _start : oldEnd + last + 1;
            }

            // A line longer than the limit ends the search at its start. A region shorter than the limit cannot hold one, so the
            // lines are checked only when it is longer.
            if (limit - _start > _maxLineUnits)
            {
                int longStart = FirstLongLine(_start, limit);
                if (longStart >= 0)
                {
                    limit = longStart;
                    _stoppedAtLongLine = true;
                }
            }

            ProcessRegion(_start, limit);
            if (_stoppedAtMaxLines || _timedOut || _stoppedAtLongLine || atEnd)
            {
                break;
            }

            // The text after the last break is a line that is not complete yet. Once it is longer than the limit it can only grow, so the
            // search ends here rather than carry it, and the buffer never holds more than the limit and one chunk.
            int carry = _end - limit;
            if (carry > _maxLineUnits)
            {
                _stoppedAtLongLine = true;
                break;
            }

            _buffer.AsSpan(limit, carry).CopyTo(_buffer);
            _start = 0;
            _end = carry;
        }

        return new ContentFileResult(false, _lines, _stoppedAtMaxLines, _stoppedAtNul, _timedOut, _stoppedAtLongLine);
    }

    /// <summary>
    /// The start of the first line in <c>[start, limit)</c> that is longer than the line limit, or -1 when every line is within it.
    /// The region starts at a line start and ends after a break, or at the end of the file.
    /// </summary>
    /// <param name="start">The first unit of the region.</param>
    /// <param name="limit">The end of the region.</param>
    private int FirstLongLine(int start, int limit)
    {
        int pos = start;
        while (pos < limit)
        {
            int newline = _buffer.AsSpan(pos, limit - pos).IndexOf(_newline);
            int end = newline < 0 ? limit : pos + newline;
            if (end - pos > _maxLineUnits)
            {
                return pos;
            }

            if (newline < 0)
            {
                break;
            }

            pos = end + 1;
        }

        return -1;
    }

    /// <summary>
    /// Searches the lines in <c>[start, limit)</c>. The region ends after a break, or at the end of the file, where a last line
    /// may have no break. Every candidate line is verified. When the prefilter is empty, every line is verified.
    /// </summary>
    /// <param name="start">The first unit of the region, the start of a line.</param>
    /// <param name="limit">The end of the region, just after a break or at the end of the file.</param>
    private void ProcessRegion(int start, int limit)
    {
        int pos = start;
        if (_prefilter.IsEmpty)
        {
            while (pos < limit)
            {
                int newline = _buffer.AsSpan(pos, limit - pos).IndexOf(_newline);
                int end = newline < 0 ? limit : pos + newline;
                if (!VerifyLine(pos, end, hasBreak: end < limit))
                {
                    return;
                }

                _lineNumber++;
                pos = end < limit ? end + 1 : limit;
            }
        }
        else
        {
            while (pos < limit)
            {
                int hit = _prefilter.IndexInUnits<T>(_buffer.AsSpan(pos, limit - pos));
                if (hit < 0)
                {
                    break;
                }

                int p = pos + hit;
                int before = _buffer.AsSpan(pos, hit).LastIndexOf(_newline);
                int lineStart = pos;
                if (before >= 0)
                {
                    lineStart = pos + before + 1;
                    _lineNumber += _buffer.AsSpan(pos, before + 1).Count(_newline);
                }

                int next = _buffer.AsSpan(p, limit - p).IndexOf(_newline);
                int end = next < 0 ? limit : p + next;
                if (!VerifyLine(lineStart, end, hasBreak: end < limit))
                {
                    return;
                }

                _lineNumber++;
                pos = end < limit ? end + 1 : limit;
            }
        }

        _lineNumber += _buffer.AsSpan(pos, limit - pos).Count(_newline);
    }

    /// <summary>
    /// Matches one line, <c>[start, end)</c>, and keeps it when it matches. A line that ends at a line break loses a
    /// <c>\r</c> just before the break, so CRLF files show the same text as LF files. Returns false when the search must stop:
    /// the limit on lines was passed or the pattern timed out.
    /// </summary>
    /// <param name="start">The first unit of the line.</param>
    /// <param name="end">The unit after the line: its break, or the end of the region.</param>
    /// <param name="hasBreak">Whether <paramref name="end"/> is a line break rather than the end of the file.</param>
    private bool VerifyLine(int start, int end, bool hasBreak)
    {
        ReadOnlySpan<char> text = AsChars(_buffer.AsSpan(start, end - start));
        if (hasBreak && text.Length > 0 && text[^1] == '\r')
        {
            text = text[..^1];
        }

        if (!_pattern.IsMatch(text))
        {
            if (_pattern.TimedOut)
            {
                _timedOut = true;
                return false;
            }

            return true;
        }

        string line = text.ToString();
        IReadOnlyList<SearchMatch> matches = _pattern.Matches(line);
        if (matches.Count == 0)
        {
            if (_pattern.TimedOut)
            {
                _timedOut = true;
                return false;
            }

            return true;
        }

        if (_lines.Count >= _maxLines)
        {
            _stoppedAtMaxLines = true;
            return false;
        }

        _lines.Add(ContentLine.Create(_lineNumber, line, matches));
        return true;
    }

    /// <summary>
    /// The characters of a unit span. UTF-16 units are already characters. UTF-8 bytes are decoded leniently into a scratch array
    /// that is reused, so a non-matching line costs no allocation. The span is valid until the next call.
    /// </summary>
    private ReadOnlySpan<char> AsChars(ReadOnlySpan<T> units)
    {
        if (typeof(T) == typeof(char))
        {
            return MemoryMarshal.Cast<T, char>(units);
        }

        ReadOnlySpan<byte> bytes = MemoryMarshal.Cast<T, byte>(units);
        if (_decoded is null || _decoded.Length < bytes.Length)
        {
            if (_decoded is not null)
            {
                ArrayPool<char>.Shared.Return(_decoded);
            }

            _decoded = ArrayPool<char>.Shared.Rent(Math.Max(bytes.Length, 256));
        }

        int count = Encoding.UTF8.GetChars(bytes, _decoded);
        return _decoded.AsSpan(0, count);
    }

    /// <summary>Makes the buffer hold at least <paramref name="required"/> units, keeping the valid ones.</summary>
    private void EnsureCapacity(int required)
    {
        if (_buffer.Length >= required)
        {
            return;
        }

        T[] bigger = ArrayPool<T>.Shared.Rent(Math.Max(required, _buffer.Length * 2));
        _buffer.AsSpan(0, _end).CopyTo(bigger);
        ArrayPool<T>.Shared.Return(_buffer);
        _buffer = bigger;
    }
}
