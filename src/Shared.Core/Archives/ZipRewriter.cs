using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Shared.Core;

/// <summary>
/// Writes a zip archive that is the kept entries of an old one, copied byte for byte, followed by the added items. A kept entry keeps its local
/// header, data and data descriptor, and its central record, with only the offset changed. An added item is written with deflate at the
/// optimal level, its CRC-32 and its sizes, which are patched into the header after the data.
/// </summary>
internal static class ZipRewriter
{
    // A file this large may not fit in 4 GB once it is compressed, so it is written with zip64 sizes from the start.
    private const long Zip64DataThreshold = 0xF0000000;
    private const int CopyBuffer = 81920;
    private const uint LocalSignature = 0x04034B50;
    private const uint CentralSignature = 0x02014B50;
    private const uint EndSignature = 0x06054B50;
    private const uint Zip64EndSignature = 0x06064B50;
    private const uint LocatorSignature = 0x07064B50;
    private const ushort Zip64ExtraId = 0x0001;
    private const ushort TimestampExtraId = 0x5455;
    private const uint FolderAttribute = 0x10;

    /// <summary>
    /// Writes the new archive to <paramref name="destination"/>, which must not exist.
    /// </summary>
    /// <param name="source">The archive that the kept entries are copied from.</param>
    /// <param name="layout">The layout of <paramref name="source"/>.</param>
    /// <param name="keep">Whether each entry of the layout is kept, by its index.</param>
    /// <param name="added">The items to add after the kept entries, each with its path in the archive.</param>
    /// <param name="destination">The file to write.</param>
    /// <param name="zip32Limit">The offset from which a 32-bit field is too small. Only a test lowers it, so that the zip64 offsets are written.</param>
    /// <param name="progress">Reports the bytes done and the bytes expected, or null.</param>
    /// <param name="cancellation">Stops the write.</param>
    internal static void Write(
        string source,
        ZipLayout layout,
        IReadOnlyList<bool> keep,
        IReadOnlyList<ArchiveAddedItem> added,
        string destination,
        long zip32Limit,
        Action<long, long>? progress,
        CancellationToken cancellation)
    {
        long expected = added.Sum(item => item.Kind == ArchiveNodeKind.File ? item.Size : 0);
        foreach (ZipRecord record in layout.Records)
        {
            if (keep[record.Index])
            {
                expected += record.LocalEnd - record.LocalOffset;
            }
        }

        long done = 0;
        void Advance(long bytes)
        {
            done += bytes;
            progress?.Invoke(done, expected);
        }

        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var directory = new List<byte[]>();
        foreach (ZipRecord record in layout.Records)
        {
            if (!keep[record.Index])
            {
                continue;
            }

            long start = output.Position;
            CopyRange(input, record.LocalOffset, record.LocalEnd - record.LocalOffset, output, cancellation, Advance);
            directory.Add(WithOffset(record.Central, start, zip32Limit));
        }

        foreach (ArchiveAddedItem item in added)
        {
            directory.Add(WriteAdded(output, item, zip32Limit, cancellation, Advance));
        }

        long directoryStart = output.Position;
        foreach (byte[] record in directory)
        {
            output.Write(record);
        }

        WriteEnd(output, directory.Count, directoryStart, output.Position - directoryStart, layout.Comment, zip32Limit);
    }

    /// <summary>
    /// The central record of a kept entry, with its local header at <paramref name="offset"/>. Without a zip64 offset the 32-bit field is changed.
    /// Otherwise the zip64 field is rebuilt, keeping its values in the order the format requires: uncompressed size, compressed size, offset.
    /// </summary>
    internal static byte[] WithOffset(byte[] central, long offset, long zip32Limit)
    {
        bool hadZip64Offset = ZipFields.U32(central, 42) == ZipLayout.Max32;
        if (offset < zip32Limit && !hadZip64Offset)
        {
            byte[] same = central.ToArray();
            BinaryPrimitives.WriteUInt32LittleEndian(same.AsSpan(42), (uint)offset);
            return same;
        }

        int nameLength = ZipFields.U16(central, 28);
        int extraLength = ZipFields.U16(central, 30);
        int commentLength = ZipFields.U16(central, 32);
        ReadOnlySpan<byte> extra = central.AsSpan(46 + nameLength, extraLength);
        var values = new List<byte>();
        if (ZipFields.U32(central, 24) == ZipLayout.Max32 || ZipFields.U32(central, 20) == ZipLayout.Max32)
        {
            if (!ZipFields.TryFindBlock(extra, Zip64ExtraId, out ReadOnlySpan<byte> old))
            {
                throw new ArchiveException("An entry of the archive has a zip64 record that is missing, so the archive is damaged.");
            }

            int needed = (ZipFields.U32(central, 24) == ZipLayout.Max32 ? 8 : 0) + (ZipFields.U32(central, 20) == ZipLayout.Max32 ? 8 : 0);
            if (old.Length < needed)
            {
                throw new ArchiveException("An entry of the archive has a zip64 record that is too short, so the archive is damaged.");
            }

            int at = 0;
            if (ZipFields.U32(central, 24) == ZipLayout.Max32)
            {
                values.AddRange(old.Slice(at, 8).ToArray());
                at += 8;
            }

            if (ZipFields.U32(central, 20) == ZipLayout.Max32)
            {
                values.AddRange(old.Slice(at, 8).ToArray());
            }
        }

        var offsetBytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(offsetBytes, (ulong)offset);
        values.AddRange(offsetBytes);

        var newExtra = new List<byte>();
        int position = 0;
        while (position + 4 <= extra.Length)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(position + 2)..]);
            if (position + 4 + size > extra.Length)
            {
                break;
            }

            if (BinaryPrimitives.ReadUInt16LittleEndian(extra[position..]) != Zip64ExtraId)
            {
                newExtra.AddRange(extra.Slice(position, 4 + size).ToArray());
            }

            position += 4 + size;
        }

        var block = new byte[4];
        BinaryPrimitives.WriteUInt16LittleEndian(block, Zip64ExtraId);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), (ushort)values.Count);
        newExtra.AddRange(block);
        newExtra.AddRange(values);
        if (newExtra.Count > ushort.MaxValue)
        {
            throw new ArchiveException("An entry of the archive has too many extra fields to be written.");
        }

        var result = new byte[46 + nameLength + newExtra.Count + commentLength];
        central.AsSpan(0, 46 + nameLength).CopyTo(result);
        newExtra.CopyTo(result, 46 + nameLength);
        central.AsSpan(46 + nameLength + extraLength, commentLength).CopyTo(result.AsSpan(46 + nameLength + newExtra.Count));
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(30), (ushort)newExtra.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(42), ZipLayout.Max32);
        return result;
    }

    /// <summary>Writes one added item at the end of the output, and returns its central record.</summary>
    private static byte[] WriteAdded(FileStream output, ArchiveAddedItem item, long zip32Limit, CancellationToken cancellation, Action<long> advance)
    {
        bool folder = item.Kind == ArchiveNodeKind.Folder;
        bool link = item.Kind == ArchiveNodeKind.Link;
        string name = folder ? item.Path + "/" : item.Path;
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        ushort flags = nameBytes.Any(b => b >= 0x80) ? (ushort)0x800 : (ushort)0;
        bool zip64 = item.Kind == ArchiveNodeKind.File && item.Size >= Zip64DataThreshold;
        bool deflate = item.Kind == ArchiveNodeKind.File && item.Size > 0;
        ushort method = deflate ? (ushort)8 : (ushort)0;
        ushort version = zip64 ? (ushort)45 : deflate ? (ushort)20 : (ushort)10;
        (ushort dosTime, ushort dosDate) = DosTime(item.ModifiedUtc);
        byte[] times = item.ModifiedUtc is { } modified ? ExtendedTime(modified) : [];
        int extraLength = (zip64 ? 20 : 0) + times.Length;

        long headerStart = output.Position;
        var header = new byte[30 + nameBytes.Length + extraLength];
        BinaryPrimitives.WriteUInt32LittleEndian(header, LocalSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), version);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), method);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), dosTime);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), dosDate);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), (ushort)extraLength);
        nameBytes.CopyTo(header, 30);
        int extraAt = 30 + nameBytes.Length;
        if (zip64)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(extraAt), Zip64ExtraId);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(extraAt + 2), 16);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(18), ZipLayout.Max32);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(22), ZipLayout.Max32);
            extraAt += 20;
        }

        times.CopyTo(header, extraAt);
        output.Write(header);
        long dataStart = output.Position;

        uint crc = 0;
        long uncompressed = 0;
        if (link)
        {
            byte[] target = Encoding.UTF8.GetBytes(item.LinkTarget ?? string.Empty);
            output.Write(target);
            crc = ArchiveCrc32.Finish(ArchiveCrc32.Update(ArchiveCrc32.Initial, target));
            uncompressed = target.Length;
        }
        else if (!folder)
        {
            (crc, uncompressed) = CopyFile(item, output, deflate, cancellation, advance);
        }

        long compressed = output.Position - dataStart;
        if (!zip64 && (compressed >= uint.MaxValue || uncompressed >= uint.MaxValue))
        {
            throw new ArchiveException($"'{item.Path}' is too large to be written to the archive.");
        }

        long end = output.Position;
        output.Position = headerStart + 14;
        var fields = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(fields, crc);
        BinaryPrimitives.WriteUInt32LittleEndian(fields.AsSpan(4), zip64 ? ZipLayout.Max32 : (uint)compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(fields.AsSpan(8), zip64 ? ZipLayout.Max32 : (uint)uncompressed);
        output.Write(fields);
        if (zip64)
        {
            var sizes = new byte[16];
            BinaryPrimitives.WriteUInt64LittleEndian(sizes, (ulong)uncompressed);
            BinaryPrimitives.WriteUInt64LittleEndian(sizes.AsSpan(8), (ulong)compressed);
            output.Position = headerStart + 30 + nameBytes.Length + 4;
            output.Write(sizes);
        }

        output.Position = end;
        return CentralRecord(item, folder, link, nameBytes, flags, version, method, dosTime, dosDate, crc, compressed, uncompressed, zip64, headerStart, zip32Limit, times);
    }

    private static byte[] CentralRecord(
        ArchiveAddedItem item,
        bool folder,
        bool link,
        byte[] nameBytes,
        ushort flags,
        ushort version,
        ushort method,
        ushort dosTime,
        ushort dosDate,
        uint crc,
        long compressed,
        long uncompressed,
        bool zip64,
        long headerStart,
        long zip32Limit,
        byte[] times)
    {
        bool offsetZip64 = headerStart >= zip32Limit;
        var extra = new List<byte>();
        if (zip64 || offsetZip64)
        {
            var values = new List<byte>();
            if (zip64)
            {
                values.AddRange(BitConverter.GetBytes((ulong)uncompressed));
                values.AddRange(BitConverter.GetBytes((ulong)compressed));
            }

            if (offsetZip64)
            {
                values.AddRange(BitConverter.GetBytes((ulong)headerStart));
            }

            extra.AddRange(BitConverter.GetBytes(Zip64ExtraId));
            extra.AddRange(BitConverter.GetBytes((ushort)values.Count));
            extra.AddRange(values);
        }

        extra.AddRange(times);
        var record = new byte[46 + nameBytes.Length + extra.Count];
        BinaryPrimitives.WriteUInt32LittleEndian(record, CentralSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(4), (ushort)((OperatingSystem.IsWindows() ? 0 : 0x300) | version));
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), version);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(10), method);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12), dosTime);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(14), dosDate);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(16), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(20), zip64 ? ZipLayout.Max32 : (uint)compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(24), zip64 ? ZipLayout.Max32 : (uint)uncompressed);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(28), (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(30), (ushort)extra.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(38), ExternalAttributes(item, folder, link));
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(42), offsetZip64 ? ZipLayout.Max32 : (uint)headerStart);
        nameBytes.CopyTo(record, 46);
        extra.CopyTo(record, 46 + nameBytes.Length);
        return record;
    }

    /// <summary>
    /// The external attributes: on unix the file type and the permission bits in the upper half, with the folder bit of the system. On Windows
    /// only the folder attribute, since there is no unix mode to write.
    /// </summary>
    private static uint ExternalAttributes(ArchiveAddedItem item, bool folder, bool link)
    {
        uint folderBit = folder ? FolderAttribute : 0;
        if (OperatingSystem.IsWindows())
        {
            return folderBit;
        }

        uint type = folder ? 0x4000u : link ? 0xA000u : 0x8000u;
        uint permissions = item.Mode is { } mode ? (uint)mode & 0xFFF : folder ? 0x1EDu : link ? 0x1FFu : 0x1A4u;
        return ((type | permissions) << 16) | folderBit;
    }

    /// <summary>Writes the content of a file through deflate, or as it is, and returns its CRC-32 and its length.</summary>
    private static (uint Crc, long Length) CopyFile(ArchiveAddedItem item, FileStream output, bool deflate, CancellationToken cancellation, Action<long> advance)
    {
        if (!ArchiveAddition.IsRegularFile(item.DiskPath))
        {
            throw new ArchiveException($"'{ArchivePaths.NameOf(item.Path)}' is gone, or is no longer a regular file, so nothing was saved.");
        }

        using var source = new FileStream(item.DiskPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        (uint crc, long length) result;
        if (deflate)
        {
            using var deflater = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true);
            result = Pump(source, deflater, cancellation, advance);
        }
        else
        {
            result = Pump(source, output, cancellation, advance);
        }

        if (result.length != item.Size)
        {
            throw new ArchiveException($"'{ArchivePaths.NameOf(item.Path)}' changed while the archive was saved, so nothing was changed.");
        }

        return (ArchiveCrc32.Finish(result.crc), result.length);
    }

    private static (uint Crc, long Length) Pump(Stream source, Stream target, CancellationToken cancellation, Action<long> advance)
    {
        var buffer = new byte[CopyBuffer];
        uint crc = ArchiveCrc32.Initial;
        long length = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            crc = ArchiveCrc32.Update(crc, buffer.AsSpan(0, read));
            target.Write(buffer, 0, read);
            length += read;
            advance(read);
        }

        return (crc, length);
    }

    private static void CopyRange(FileStream input, long from, long length, Stream output, CancellationToken cancellation, Action<long> advance)
    {
        if (from < 0 || length < 0 || from + length > input.Length)
        {
            throw new ArchiveException("The archive changed while it was being saved, so nothing was changed.");
        }

        input.Position = from;
        var buffer = new byte[CopyBuffer];
        long remaining = length;
        while (remaining > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            int read = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (read == 0)
            {
                throw new ArchiveException("The archive changed while it was being saved, so nothing was changed.");
            }

            output.Write(buffer, 0, read);
            remaining -= read;
            advance(read);
        }
    }

    private static void WriteEnd(FileStream output, int count, long directoryStart, long directorySize, byte[] comment, long zip32Limit)
    {
        bool zip64 = count >= ZipLayout.Max16 || directoryStart >= zip32Limit || directorySize >= zip32Limit;
        if (zip64)
        {
            long end64 = output.Position;
            var record = new byte[56];
            BinaryPrimitives.WriteUInt32LittleEndian(record, Zip64EndSignature);
            BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(4), 44);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12), 45);
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(14), 45);
            BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(24), (ulong)count);
            BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), (ulong)count);
            BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(40), (ulong)directorySize);
            BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(48), (ulong)directoryStart);
            output.Write(record);

            var locator = new byte[20];
            BinaryPrimitives.WriteUInt32LittleEndian(locator, LocatorSignature);
            BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), (ulong)end64);
            BinaryPrimitives.WriteUInt32LittleEndian(locator.AsSpan(16), 1);
            output.Write(locator);
        }

        var end = new byte[22 + comment.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(end, EndSignature);
        ushort shortCount = (ushort)Math.Min(count, ZipLayout.Max16);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(8), shortCount);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(10), shortCount);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(12), directorySize >= zip32Limit ? ZipLayout.Max32 : (uint)directorySize);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(16), directoryStart >= zip32Limit ? ZipLayout.Max32 : (uint)directoryStart);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(20), (ushort)comment.Length);
        comment.CopyTo(end, 22);
        output.Write(end);
    }

    /// <summary>The DOS time and date of a time, in local time as DOS has it. A time outside 1980 to 2107 is clamped to that range.</summary>
    private static (ushort Time, ushort Date) DosTime(DateTime? utc)
    {
        DateTime local = utc is { } time ? DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime() : new DateTime(1980, 1, 1);
        if (local.Year < 1980)
        {
            local = new DateTime(1980, 1, 1);
        }
        else if (local.Year > 2107)
        {
            local = new DateTime(2107, 12, 31, 23, 59, 58);
        }

        ushort date = (ushort)(((local.Year - 1980) << 9) | (local.Month << 5) | local.Day);
        ushort dosTime = (ushort)((local.Hour << 11) | (local.Minute << 5) | (local.Second / 2));
        return (dosTime, date);
    }

    /// <summary>The extended timestamp field with the modified time, in unix seconds. It is empty when the time is out of range.</summary>
    private static byte[] ExtendedTime(DateTime utc)
    {
        long seconds = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();
        if (seconds < int.MinValue || seconds > int.MaxValue)
        {
            return [];
        }

        var block = new byte[9];
        BinaryPrimitives.WriteUInt16LittleEndian(block, TimestampExtraId);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), 5);
        block[4] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(5), (int)seconds);
        return block;
    }
}
