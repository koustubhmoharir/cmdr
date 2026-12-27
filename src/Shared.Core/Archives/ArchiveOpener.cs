using System.IO.Compression;

namespace Shared.Core;

/// <summary>An archive that is open for one forward pass. Disposing it closes the file.</summary>
internal sealed record OpenedArchive(ArchiveFormat Format, IArchiveReader Reader) : IDisposable
{
    public void Dispose() => Reader.Dispose();
}

/// <summary>
/// Finds the format of an archive from its content, and opens a reader for it. The name and the extension of the file are not used.
/// </summary>
internal static class ArchiveOpener
{
    private const int BlockSize = 512;
    private const int UstarOffset = 257;
    private const int ChecksumOffset = 148;
    private const int ChecksumLength = 8;
    private const int ZipSignatureLength = 4;
    private const byte Pk = (byte)'P';
    private const byte K = (byte)'K';

    /// <summary>Detects the format, then opens a reader for it.</summary>
    /// <exception cref="ArchiveException">The content is not an archive that termex reads.</exception>
    internal static OpenedArchive Open(string path, CancellationToken cancellation)
    {
        ArchiveFormat format = Detect(path);
        string name = Path.GetFileName(path);
        switch (format)
        {
            case ArchiveFormat.Zip:
            {
                FileStream zip = OpenFile(path);
                return new OpenedArchive(format, new ZipArchiveReader(zip, name, cancellation));
            }

            case ArchiveFormat.Tar:
            {
                FileStream tar = OpenFile(path);
                return new OpenedArchive(format, new TarArchiveReader(new ChunkLimitStream(tar, cancellation), tar, name));
            }

            default:
            {
                FileStream file = OpenFile(path);
                var gzip = new GZipStream(file, CompressionMode.Decompress);
                return new OpenedArchive(format, new TarArchiveReader(new ChunkLimitStream(gzip, cancellation), file, name));
            }
        }
    }

    /// <summary>The format of the file: zip by its signature, gzip by its signature with a tar inside, or plain tar by its header.</summary>
    /// <exception cref="ArchiveException">Nothing that termex reads is in the file.</exception>
    internal static ArchiveFormat Detect(string path)
    {
        string name = Path.GetFileName(path);
        byte[] head = ReadPrefix(path, ZipSignatureLength);
        if (head.Length == ZipSignatureLength && head[0] == Pk && head[1] == K && IsZipSignature(head[2], head[3]))
        {
            return ArchiveFormat.Zip;
        }

        if (head.Length >= 2 && head[0] == 0x1F && head[1] == 0x8B)
        {
            if (!LooksLikeTar(ReadGzipPrefix(path, name)))
            {
                throw new ArchiveException($"'{name}' is a gzip file, but it does not hold a tar archive, so termex cannot extract it.");
            }

            return ArchiveFormat.TarGzip;
        }

        if (LooksLikeTar(ReadPrefix(path, BlockSize)))
        {
            return ArchiveFormat.Tar;
        }

        throw new ArchiveException($"'{name}' is not a zip, tar or tar.gz archive, so termex cannot extract it.");
    }

    // The local header (PK 3 4), and the end of an empty archive (PK 5 6). A spanned archive is not supported.
    private static bool IsZipSignature(byte third, byte fourth) =>
        (third == 3 && fourth == 4) || (third == 5 && fourth == 6);

    /// <summary>
    /// Whether the first block is a tar header: the ustar magic, or a checksum that adds up. An all-zero block is the end of an empty tar.
    /// </summary>
    private static bool LooksLikeTar(byte[] block)
    {
        if (block.Length < BlockSize)
        {
            return false;
        }

        if (block.AsSpan(UstarOffset, 5).SequenceEqual("ustar"u8))
        {
            return true;
        }

        if (block.AsSpan().IndexOfAnyExcept((byte)0) < 0)
        {
            return true;
        }

        long stored = ParseOctal(block.AsSpan(ChecksumOffset, ChecksumLength));
        if (stored < 0)
        {
            return false;
        }

        // The checksum is summed with its own field counted as spaces.
        long sum = 0;
        for (int i = 0; i < BlockSize; i++)
        {
            sum += i >= ChecksumOffset && i < ChecksumOffset + ChecksumLength ? (byte)' ' : block[i];
        }

        return sum == stored;
    }

    private static long ParseOctal(ReadOnlySpan<byte> field)
    {
        int i = 0;
        while (i < field.Length && (field[i] == ' ' || field[i] == 0))
        {
            i++;
        }

        long value = 0;
        int digits = 0;
        for (; i < field.Length && field[i] >= '0' && field[i] <= '7'; i++, digits++)
        {
            value = value * 8 + (field[i] - '0');
        }

        return digits == 0 ? -1 : value;
    }

    private static FileStream OpenFile(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static byte[] ReadPrefix(string path, int count)
    {
        using FileStream file = OpenFile(path);
        return ReadUpTo(file, count);
    }

    private static byte[] ReadGzipPrefix(string path, string name)
    {
        try
        {
            using FileStream file = OpenFile(path);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            return ReadUpTo(gzip, BlockSize);
        }
        catch (InvalidDataException ex)
        {
            throw new ArchiveException($"'{name}' is a damaged gzip file, so termex cannot extract it.", ex);
        }
    }

    /// <summary>Reads up to <paramref name="count"/> bytes, fewer only at the end of the stream.</summary>
    private static byte[] ReadUpTo(Stream stream, int count)
    {
        var buffer = new byte[count];
        int filled = 0;
        while (filled < count)
        {
            int read = stream.Read(buffer, filled, count - filled);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled == count ? buffer : buffer[..filled];
    }
}
