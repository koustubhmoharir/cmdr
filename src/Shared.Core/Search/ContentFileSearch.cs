using System.Buffers;
using System.Text;

namespace Shared.Core;

/// <summary>
/// Reads bytes of a file at a file offset, as <c>pread</c> or <see cref="RandomAccess.Read(Microsoft.Win32.SafeHandles.SafeFileHandle, Span{byte}, long)"/>
/// does. It returns the number of bytes read, which is 0 at the end of the file. It may fill the buffer only partly.
/// </summary>
/// <param name="buffer">The buffer to fill.</param>
/// <param name="offset">The offset in the file of the first byte to read.</param>
public delegate int ReadAt(Span<byte> buffer, long offset);

/// <summary>
/// The outcome of searching one file. <see cref="IsBinary"/> files have no lines. <see cref="StoppedAtMaxLines"/> means that
/// the file had more matching lines than the limit, and the search stopped after the last line it kept.
/// <see cref="StoppedAtNul"/> means a NUL byte was found after the first chunk of a UTF-8 file, so the search ended there,
/// keeping the lines before it. <see cref="TimedOut"/> means the regex timed out, and the lines are then incomplete.
/// <see cref="StoppedAtLongLine"/> means a line was longer than the line limit, so the search ended before it, keeping the lines
/// before it.
/// </summary>
/// <param name="IsBinary">True when the first chunk held a NUL byte, so the file is skipped.</param>
/// <param name="Lines">The matching lines in file order.</param>
/// <param name="StoppedAtMaxLines">True when the limit on the number of lines was reached and another match was found.</param>
/// <param name="StoppedAtNul">True when a later NUL byte ended the search.</param>
/// <param name="TimedOut">True when the pattern timed out. The lines found so far are kept.</param>
/// <param name="StoppedAtLongLine">True when a line longer than the line limit ended the search.</param>
public sealed record ContentFileResult(
    bool IsBinary,
    IReadOnlyList<ContentLine> Lines,
    bool StoppedAtMaxLines,
    bool StoppedAtNul,
    bool TimedOut,
    bool StoppedAtLongLine);

/// <summary>
/// The content search of one file, on bytes in memory or read through a <see cref="ReadAt"/>. A file is read in chunks of a
/// given size, and each chunk is searched line by line: the prefilter finds the candidate lines on the raw bytes or characters,
/// and only a candidate is decoded and matched with the <see cref="SearchPattern"/>.
/// </summary>
/// <remarks>
/// <para>
/// Encoding. A file that starts with a UTF-16 byte order mark is decoded in chunks with a stateful decoder and searched as
/// characters. Any other file is searched as UTF-8 bytes. The UTF-8 byte order mark is skipped. A NUL byte in the first chunk
/// makes a file that is not UTF-16 binary, and it is skipped. A NUL in a later chunk ends the search: the lines whose line
/// break comes before the NUL are kept, and the partial line before it is not searched.
/// </para>
/// <para>
/// Lines. A line ends at <c>\n</c>, and a <c>\r</c> before it is not part of the text. A line is complete only once its
/// break is read, so a line that straddles two chunks is carried over, and the buffer grows when one line is longer than a
/// chunk. A candidate is decoded once, leniently, for matching and for display. Lines are never decoded when the prefilter
/// rules them out, and line numbers in the skipped text are counted with a vectorized count of <c>\n</c>.
/// </para>
/// </remarks>
public static class ContentFileSearch
{
    /// <summary>The chunk size of a file read: 256 KB, as the editors read whole files in pages of this size.</summary>
    public const int DefaultBufferSize = 256 * 1024;

    /// <summary>
    /// The longest line that is searched, in UTF-16 units or UTF-8 bytes: 16 MiB. A longer line ends the search of its file, so one
    /// huge line cannot make a worker hold an unbounded amount of text.
    /// </summary>
    internal const int DefaultMaxLineUnits = 16 * 1024 * 1024;

    /// <summary>
    /// Searches one file. The prefilter must be built from the same query as the pattern. The search stops early when the
    /// pattern times out, when <paramref name="maxLines"/> is reached and another line matches, when a line is longer than
    /// 16 MiB, or when cancelled.
    /// </summary>
    /// <param name="read">Reads the file at an offset.</param>
    /// <param name="pattern">The matcher, from the same query as <paramref name="prefilter"/>.</param>
    /// <param name="prefilter">The candidate finder. An empty prefilter makes every line a candidate.</param>
    /// <param name="maxLines">The most matching lines to keep. Zero keeps none and reports the stop at the first match.</param>
    /// <param name="bufferSize">The chunk size in bytes. At least 4.</param>
    /// <param name="cancellationToken">Checked before each chunk.</param>
    /// <returns>The result. A binary file has no lines.</returns>
    /// <exception cref="ArgumentNullException">A delegate or the pattern or the prefilter is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLines"/> is negative, or <paramref name="bufferSize"/> is below 4.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static ContentFileResult Search(
        ReadAt read,
        SearchPattern pattern,
        ContentPrefilter prefilter,
        int maxLines,
        int bufferSize = DefaultBufferSize,
        CancellationToken cancellationToken = default)
    {
        return SearchWithLineLimit(read, pattern, prefilter, maxLines, bufferSize, DefaultMaxLineUnits, cancellationToken);
    }

    /// <summary>
    /// The search of <see cref="Search(ReadAt, SearchPattern, ContentPrefilter, int, int, CancellationToken)"/> with the longest line given,
    /// so that a test can use a small limit. Parameters and exceptions are as there.
    /// </summary>
    /// <param name="maxLineUnits">The longest line that is searched, in units. At least 1.</param>
    internal static ContentFileResult SearchWithLineLimit(
        ReadAt read,
        SearchPattern pattern,
        ContentPrefilter prefilter,
        int maxLines,
        int bufferSize,
        int maxLineUnits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(prefilter);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLines);
        ArgumentOutOfRangeException.ThrowIfLessThan(bufferSize, 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLineUnits, 1);

        // The first chunk is read once, both to tell the encoding by its byte order mark and as the first chunk of the search: most files
        // fit in it, so a file costs one read. A first chunk that is short means the file ended inside it, so no further read is made.
        byte[] first = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            int firstLength = ReadFully(read, first.AsSpan(0, bufferSize), 0);
            ReadAt cached = (buffer, offset) =>
            {
                if (offset < firstLength)
                {
                    int count = Math.Min(buffer.Length, firstLength - (int)offset);
                    first.AsSpan((int)offset, count).CopyTo(buffer);
                    return count;
                }

                return firstLength < bufferSize ? 0 : read(buffer, offset);
            };

            if (firstLength >= 2 && IsUtf16Bom(first[0], first[1]))
            {
                return SearchUtf16(cached, first[0] == 0xFE, pattern, prefilter, maxLines, bufferSize, maxLineUnits, cancellationToken);
            }

            int skip = firstLength >= 3 && first[0] == 0xEF && first[1] == 0xBB && first[2] == 0xBF ? 3 : 0;
            return SearchUtf8(cached, skip, pattern, prefilter, maxLines, bufferSize, maxLineUnits, cancellationToken);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(first);
        }
    }

    /// <summary>Searches the bytes of a file that is not UTF-16. The first chunk is checked for NUL and the rest is searched as UTF-8.</summary>
    private static ContentFileResult SearchUtf8(
        ReadAt read,
        int skip,
        SearchPattern pattern,
        ContentPrefilter prefilter,
        int maxLines,
        int bufferSize,
        int maxLineUnits,
        CancellationToken cancellationToken)
    {
        long offset = 0;
        ContentFill<byte> fill = destination =>
        {
            int count = ReadFully(read, destination, offset);
            offset += count;
            return count;
        };

        var scanner = new ContentFileSearchScanner<byte>(
            fill,
            bufferSize,
            newline: (byte)'\n',
            detectNul: true,
            skip,
            pattern,
            prefilter,
            maxLines,
            maxLineUnits,
            cancellationToken);
        return scanner.Run();
    }

    /// <summary>Searches a UTF-16 file: its bytes are decoded in chunks, and the characters are searched.</summary>
    private static ContentFileResult SearchUtf16(
        ReadAt read,
        bool bigEndian,
        SearchPattern pattern,
        ContentPrefilter prefilter,
        int maxLines,
        int bufferSize,
        int maxLineUnits,
        CancellationToken cancellationToken)
    {
        Decoder decoder = new UnicodeEncoding(bigEndian, byteOrderMark: false).GetDecoder();
        byte[] raw = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            long offset = 2;
            ContentFill<char> fill = destination =>
            {
                while (true)
                {
                    int count = ReadFully(read, raw.AsSpan(0, bufferSize), offset);
                    offset += count;
                    if (count == 0)
                    {
                        return decoder.GetChars(ReadOnlySpan<byte>.Empty, destination, flush: true);
                    }

                    int chars = decoder.GetChars(raw.AsSpan(0, count), destination, flush: false);
                    if (chars > 0)
                    {
                        return chars;
                    }
                }
            };

            // A chunk of bytes decodes to at most one char per two bytes, plus one for a byte left over from the chunk before.
            var scanner = new ContentFileSearchScanner<char>(
                fill,
                bufferSize / 2 + 1,
                newline: '\n',
                detectNul: false,
                skip: 0,
                pattern,
                prefilter,
                maxLines,
                maxLineUnits,
                cancellationToken);
            return scanner.Run();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(raw);
        }
    }

    /// <summary>True for the UTF-16 byte order marks, FF FE (little endian) and FE FF (big endian).</summary>
    private static bool IsUtf16Bom(byte first, byte second)
    {
        return (first == 0xFF && second == 0xFE) || (first == 0xFE && second == 0xFF);
    }

    /// <summary>
    /// Fills the destination from the file at <paramref name="offset"/>, reading until it is full or the file ends. A short
    /// count therefore means the end of the file.
    /// </summary>
    private static int ReadFully(ReadAt read, Span<byte> destination, long offset)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int count = read(destination[total..], offset + total);
            if (count <= 0)
            {
                break;
            }

            total += Math.Min(count, destination.Length - total);
        }

        return total;
    }
}
