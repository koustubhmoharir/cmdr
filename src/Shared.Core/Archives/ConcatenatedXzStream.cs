using SharpCompress.Compressors.Xz;

namespace Shared.Core;

/// <summary>
/// The decompressed content of an xz file that may hold several xz streams one after the other, as a file made by concatenating two
/// compressed files does. The library's stream ends after the first one, and it stops exactly at the end of it, so the next stream starts
/// where the library's position is. Between two streams there may be zero padding, in multiples of four bytes. Any other byte after a
/// stream that does not begin another stream is damage. The blocks and the checks of each stream are checked by the library.
/// </summary>
internal sealed class ConcatenatedXzStream(ArchiveFile file, string archiveName, CancellationToken cancellation) : ForwardStream
{
    private static readonly byte[] Magic = [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00];
    private const int PaddingUnit = 4;
    private const int PaddingChunk = 4096;

    private XZStream? _current;
    private bool _started;
    private bool _ended;

    public override int Read(byte[] buffer, int offset, int count)
    {
        // A read of nothing says nothing about the stream: the library answers 0 to it, which is not the end.
        if (count == 0)
        {
            return 0;
        }

        while (!_ended)
        {
            if (_current is null)
            {
                if (_started && !StartNextStream())
                {
                    _ended = true;
                    break;
                }

                _started = true;
                _current = Guard(() => new XZStream(file));
            }

            XZStream current = _current;
            int read = Guard(() => current.Read(buffer, offset, count));
            if (read > 0)
            {
                return read;
            }

            // This stream has ended. The library is not disposed: it does not own the file, and the next stream is read from the same place.
            _current = null;
        }

        return 0;
    }

    /// <summary>Skips the padding after a stream, and positions the file at the next stream when there is one.</summary>
    /// <returns>False at the end of the file, true when another stream begins where the file is positioned.</returns>
    private bool StartNextStream()
    {
        var chunk = new byte[PaddingChunk];
        long zeros = 0;
        while (true)
        {
            int read = Guard(() => file.Read(chunk, 0, chunk.Length));
            if (read == 0)
            {
                RequirePadding(zeros);
                return false;
            }

            int zeroes = 0;
            while (zeroes < read && chunk[zeroes] == 0)
            {
                zeroes++;
            }

            zeros += zeroes;
            if (zeroes < read)
            {
                RequirePadding(zeros);

                // The first byte that is not zero is where the next stream must begin.
                long next = file.Position - read + zeroes;
                Guard(() => file.Seek(next, SeekOrigin.Begin));
                byte[] head = new byte[Magic.Length];
                int got = Guard(() => ReadUpTo(head));
                if (got < Magic.Length || !head.AsSpan().SequenceEqual(Magic))
                {
                    throw Damaged("it has bytes after the end of an xz stream that do not begin another one");
                }

                Guard(() => file.Seek(next, SeekOrigin.Begin));
                return true;
            }
        }
    }

    private int ReadUpTo(byte[] head)
    {
        int filled = 0;
        while (filled < head.Length)
        {
            int read = file.Read(head, filled, head.Length - filled);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled;
    }

    private void RequirePadding(long zeros)
    {
        if (zeros % PaddingUnit != 0)
        {
            throw Damaged("its padding after an xz stream is not a multiple of four bytes");
        }
    }

    private T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ArchiveException))
        {
            throw ArchiveErrors.Translate(ex, archiveName, cancellation);
        }
    }

    private ArchiveException Damaged(string reason) => new($"'{archiveName}' is damaged: {reason}.");
}
