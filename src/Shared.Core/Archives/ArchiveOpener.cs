using System.IO.Compression;
using System.Text.RegularExpressions;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.ZStandard;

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
    private const int SignatureLength = 8;

    private static readonly byte[] SevenZipSignature = [0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C];
    private static readonly byte[] RarSignature4 = [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x00];
    private static readonly byte[] RarSignature5 = [0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00];
    private static readonly byte[] XzSignature = [0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00];
    private static readonly byte[] ZstdSignature = [0x28, 0xB5, 0x2F, 0xFD];

    // A file named as one part of a split archive, such as archive.7z.001 or archive.zip.001. The parts of 7z and zip are not read.
    private static readonly Regex SplitPart = new(
        @"\.(7z|zip|rar|tar|gz|tgz|xz|bz2|zst|txz|tbz2|tbz|tzst)\.\d{3}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Detects the format, then opens a reader for it.</summary>
    /// <param name="path">The archive's file. For a split rar, any of its parts.</param>
    /// <param name="cancellation">Stops the reading. It is checked before each read of the file.</param>
    /// <param name="forward">
    /// Whether the content is read in a forward pass, as an extraction does. A scan passes false, and a 7z or rar archive is then listed without
    /// reading its content, unless a link's target is stored as content.
    /// </param>
    /// <exception cref="ArchiveException">The content is not an archive that termex reads, it is damaged, or it is protected by a password.</exception>
    internal static OpenedArchive Open(string path, CancellationToken cancellation, bool forward = true)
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
                return new OpenedArchive(format, new TarArchiveReader(new ChunkLimitStream(tar, cancellation), tar, name, cancellation));
            }

            case ArchiveFormat.TarGzip:
            case ArchiveFormat.TarXz:
            case ArchiveFormat.TarBzip2:
            case ArchiveFormat.TarZstd:
                return OpenCompressedTar(format, path, cancellation, file => Decompress(format, file, name, cancellation));

            case ArchiveFormat.SevenZip:
            {
                var file = new ArchiveFile(path, cancellation);
                return new OpenedArchive(format, new SevenZipArchiveReader(file, name, cancellation, forward));
            }

            case ArchiveFormat.Rar:
            {
                IReadOnlyList<string> parts = RarVolumes.Find(path);
                return new OpenedArchive(format, new RarArchiveReader(parts, name, cancellation, forward));
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(path), format, "The format has no reader.");
        }
    }

    private static OpenedArchive OpenCompressedTar(ArchiveFormat format, string path, CancellationToken cancellation, Func<ArchiveFile, Stream> decompress)
    {
        string name = Path.GetFileName(path);
        var file = new ArchiveFile(path, cancellation);
        try
        {
            Stream data = decompress(file);
            return new OpenedArchive(format, new TarArchiveReader(new ChunkLimitStream(data, cancellation), file, name, cancellation));
        }
        catch (Exception ex) when (ex is not (ArchiveException or OperationCanceledException))
        {
            file.Dispose();
            throw ArchiveErrors.Translate(ex, name, cancellation);
        }
    }

    /// <summary>
    /// Writes the plain tar that a compressed tar holds to <paramref name="destination"/>, which must not exist. The decompression is the one that
    /// reading uses, so a damaged file fails here as it fails there. The tar is then read through once, which finds a tar that was cut short.
    /// </summary>
    /// <exception cref="ArchiveException">The file is damaged, or the disk is full.</exception>
    /// <exception cref="OperationCanceledException">The cancellation was requested.</exception>
    internal static void WriteTar(
        ArchiveFormat format, string path, string destination, CancellationToken cancellation, Action<long, long>? progress = null)
    {
        string name = Path.GetFileName(path);
        try
        {
            using var file = new ArchiveFile(path, cancellation, progress);
            using Stream data = Decompress(format, file, name, cancellation);
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            new ChunkLimitStream(data, cancellation).CopyTo(output);
        }
        catch (IOException ex) when (FileJobRun.IsDiskFull(ex))
        {
            throw new ArchiveException($"There is not enough free space in the temporary folder to unpack '{name}', so nothing was opened.", ex);
        }
        catch (Exception ex) when (ex is not (ArchiveException or OperationCanceledException))
        {
            throw ArchiveErrors.Translate(ex, name, cancellation);
        }

        using OpenedArchive plain = Open(destination, cancellation, forward: true);
        while (plain.Reader.Next() is not null)
        {
        }
    }

    /// <summary>The decompressing stream of a compressed tar, over the file it reads. The same streams are used for reading and for writing the tar.</summary>
    private static Stream Decompress(ArchiveFormat format, ArchiveFile file, string name, CancellationToken cancellation) => format switch
    {
        ArchiveFormat.TarGzip => new GZipStream(file, CompressionMode.Decompress),
        ArchiveFormat.TarXz => new ConcatenatedXzStream(file, name, cancellation),
        ArchiveFormat.TarBzip2 => BZip2Stream.Create(file, SharpCompress.Compressors.CompressionMode.Decompress, true, false, false),
        ArchiveFormat.TarZstd => new DecompressionStream(file),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "The format is not a compressed tar."),
    };

    /// <summary>The format of the file: zip by its signature, gzip by its signature with a tar inside, or plain tar by its header.</summary>
    /// <exception cref="ArchiveException">Nothing that termex reads is in the file.</exception>
    internal static ArchiveFormat Detect(string path)
    {
        string name = Path.GetFileName(path);
        if (SpecialFile.IsKnownNotRegular(path))
        {
            throw new ArchiveException(SpecialFile.Refusal(path));
        }

        if (SplitPart.IsMatch(name))
        {
            throw new ArchiveException($"'{name}' is one part of a split archive, which termex does not extract.");
        }

        byte[] head = ReadPrefix(path, SignatureLength);
        if (head.Length >= ZipSignatureLength && head[0] == Pk && head[1] == K && IsZipSignature(head[2], head[3]))
        {
            return ArchiveFormat.Zip;
        }

        if (StartsWith(head, SevenZipSignature))
        {
            return ArchiveFormat.SevenZip;
        }

        if (StartsWith(head, RarSignature4) || StartsWith(head, RarSignature5))
        {
            return ArchiveFormat.Rar;
        }

        if (StartsWith(head, XzSignature))
        {
            RequireTar(path, name, "xz", file => Decompress(ArchiveFormat.TarXz, file, name, CancellationToken.None), "an xz");
            return ArchiveFormat.TarXz;
        }

        if (head.Length >= 4 && head[0] == 'B' && head[1] == 'Z' && head[2] == 'h' && head[3] is >= (byte)'1' and <= (byte)'9')
        {
            RequireTar(path, name, "bzip2", file => Decompress(ArchiveFormat.TarBzip2, file, name, CancellationToken.None), "a bzip2");
            return ArchiveFormat.TarBzip2;
        }

        if (StartsWith(head, ZstdSignature))
        {
            RequireTar(path, name, "zstandard", file => Decompress(ArchiveFormat.TarZstd, file, name, CancellationToken.None), "a zstandard");
            return ArchiveFormat.TarZstd;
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

        throw new ArchiveException($"'{name}' is not a supported archive. termex extracts zip, 7z, rar, tar, tar.gz, tar.xz, tar.bz2 and tar.zst.");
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

    private static bool StartsWith(byte[] head, byte[] signature) =>
        head.Length >= signature.Length && head.AsSpan(0, signature.Length).SequenceEqual(signature);

    /// <summary>
    /// Checks that a compressed file holds a tar archive, by the first block of what it decompresses to. A failure of the compression is
    /// damage; the message says that the file is not a tar archive as well, since the first block may be the damage.
    /// </summary>
    private static void RequireTar(string path, string name, string kind, Func<ArchiveFile, Stream> decompress, string article)
    {
        using var file = new ArchiveFile(path, CancellationToken.None);
        try
        {
            using Stream data = decompress(file);
            if (!LooksLikeTar(ReadUpTo(data, BlockSize)))
            {
                throw new ArchiveException($"'{name}' is {article} file, but it does not hold a tar archive, or it is damaged, so termex cannot extract it.");
            }
        }
        catch (Exception ex) when (ex is not (ArchiveException or OperationCanceledException))
        {
            throw ArchiveErrors.Translate(ex, name, CancellationToken.None);
        }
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
