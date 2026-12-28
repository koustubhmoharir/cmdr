using System.Buffers.Binary;

namespace Shared.Core;

/// <summary>
/// An archive whose layout termex does not rewrite. <see cref="Message"/> completes the sentence "This archive ..." for the user, so it names
/// what the archive has, in the words of the file.
/// </summary>
internal sealed class LayoutRefusedException(string reason) : Exception(reason)
{
    /// <summary>The reason, as a verb phrase that completes "This archive ...".</summary>
    public string Reason => Message;
}

/// <summary>
/// One entry of a zip archive as its central directory has it: the raw central record, which is copied when the entry is kept, and where its
/// local data is. <see cref="LocalEnd"/> is the end of the entry's own bytes: its local header, its data and its data descriptor if it has one.
/// Bytes between that and the next local header belong to no entry, and are not copied, so a kept entry never takes in a dropped one.
/// </summary>
internal sealed record ZipRecord(int Index, byte[] Central, long LocalOffset, long LocalEnd);

/// <summary>
/// The layout of a zip archive, read from its end record, its zip64 records and its central directory. Every offset and length is checked
/// against the file, and a layout that termex does not rewrite is refused with a <see cref="LayoutRefusedException"/>, which gives the reason.
/// </summary>
internal sealed class ZipLayout
{
    internal const ushort Max16 = 0xFFFF;
    internal const uint Max32 = 0xFFFFFFFF;

    private const int EndRecordSize = 22;
    private const ushort DataDescriptorFlag = 0x0008;
    private const int MaxDescriptorLength = 24;
    private static readonly byte[] DescriptorSignature = [0x50, 0x4B, 0x07, 0x08];
    private const int MaxCommentSize = 65535;
    private const int LocatorSize = 20;
    private const int Zip64EndSize = 56;
    private const int CentralHeaderSize = 46;
    private const int LocalHeaderSize = 30;

    private ZipLayout(IReadOnlyList<ZipRecord> records, byte[] comment)
    {
        Records = records;
        Comment = comment;
    }

    /// <summary>The entries, in the order of the central directory.</summary>
    internal IReadOnlyList<ZipRecord> Records { get; }

    /// <summary>The comment of the archive, as the file has it.</summary>
    internal byte[] Comment { get; }

    /// <summary>
    /// Reads the layout of the zip in <paramref name="path"/>. The names are those of the zip library, which lists the entries; the number of
    /// central records must be the same.
    /// </summary>
    /// <exception cref="LayoutRefusedException">The layout is one that termex does not rewrite.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    internal static ZipLayout Read(string path, IReadOnlyList<string> names)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Read(file, names);
    }

    /// <inheritdoc cref="Read(string, IReadOnlyList{string})"/>
    internal static ZipLayout Read(Stream file, IReadOnlyList<string> names)
    {
        long length = file.Length;
        if (length < EndRecordSize)
        {
            throw Refuse("is not a zip archive that termex can rewrite");
        }

        int tailLength = (int)Math.Min(length, EndRecordSize + MaxCommentSize);
        byte[] tail = ReadAt(file, length - tailLength, tailLength);
        int eocd = FindEndRecord(tail);
        if (eocd < 0)
        {
            throw Refuse("has no end record");
        }

        long eocdPosition = length - tailLength + eocd;
        long entries = ZipFields.U16(tail, eocd + 10);
        long directorySize = ZipFields.U32(tail, eocd + 12);
        long directoryOffset = ZipFields.U32(tail, eocd + 16);
        int commentLength = ZipFields.U16(tail, eocd + 20);
        byte[] comment = tail[(eocd + EndRecordSize)..(eocd + EndRecordSize + commentLength)];
        bool disks = ZipFields.U16(tail, eocd + 4) != 0 || ZipFields.U16(tail, eocd + 6) != 0;
        bool zip64 = entries == Max16 || directorySize == Max32 || directoryOffset == Max32 || ZipFields.U16(tail, eocd + 4) == Max16;
        if (zip64)
        {
            (entries, directorySize, directoryOffset, disks) = ReadZip64End(file, eocdPosition, disks);
        }

        if (disks)
        {
            throw Refuse("is split across more than one disk");
        }

        if (directoryOffset < 0 || directorySize < 0 || directoryOffset + directorySize > length || directorySize > int.MaxValue)
        {
            throw Refuse("has a directory that lies outside the file");
        }

        if (entries != names.Count)
        {
            throw Refuse("has a number of entries that differs from the list of its entries");
        }

        byte[] directory = ReadAt(file, directoryOffset, (int)directorySize);
        if (entries > 0 && directory.Length >= 4 && directory.AsSpan(0, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x08, 0x06 }))
        {
            throw Refuse("has an encrypted directory");
        }

        List<ZipRecord> records = ReadCentral(directory, entries, directoryOffset, names);
        return new ZipLayout(Locate(file, records, directoryOffset), comment);
    }

    /// <summary>The position of the end record, which is the last one whose comment length reaches the end of the file, or -1.</summary>
    private static int FindEndRecord(byte[] tail)
    {
        for (int i = tail.Length - EndRecordSize; i >= 0; i--)
        {
            if (tail.AsSpan(i, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x05, 0x06 }) && i + EndRecordSize + ZipFields.U16(tail, i + 20) == tail.Length)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The entries, disks and directory of a zip64 end record, which the locator before the end record points at.</summary>
    private static (long Entries, long DirectorySize, long DirectoryOffset, bool Disks) ReadZip64End(Stream file, long eocdPosition, bool disks)
    {
        if (eocdPosition < LocatorSize)
        {
            throw Refuse("has a damaged zip64 end record");
        }

        byte[] locator = ReadAt(file, eocdPosition - LocatorSize, LocatorSize);
        if (!locator.AsSpan(0, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x06, 0x07 }))
        {
            throw Refuse("has a damaged zip64 end record");
        }

        bool multipleDisks = ZipFields.U32(locator, 16) != 1;
        long end64 = ZipFields.U64(locator, 8);
        if (end64 < 0 || end64 + Zip64EndSize > file.Length)
        {
            throw Refuse("has a damaged zip64 end record");
        }

        byte[] record = ReadAt(file, end64, Zip64EndSize);
        if (!record.AsSpan(0, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x06, 0x06 }))
        {
            throw Refuse("has a damaged zip64 end record");
        }

        bool split = multipleDisks || disks || ZipFields.U32(record, 16) != 0 || ZipFields.U32(record, 20) != 0;
        return (ZipFields.U64(record, 32), ZipFields.U64(record, 40), ZipFields.U64(record, 48), split);
    }

    private static List<ZipRecord> ReadCentral(byte[] directory, long entries, long directoryOffset, IReadOnlyList<string> names)
    {
        var records = new List<ZipRecord>();
        int position = 0;
        for (int index = 0; index < entries; index++)
        {
            if (position + CentralHeaderSize > directory.Length || !directory.AsSpan(position, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x01, 0x02 }))
            {
                throw Refuse("has a directory whose entries are damaged");
            }

            int nameLength = ZipFields.U16(directory, position + 28);
            int extraLength = ZipFields.U16(directory, position + 30);
            int commentLength = ZipFields.U16(directory, position + 32);
            int total = CentralHeaderSize + nameLength + extraLength + commentLength;
            if (position + total > directory.Length)
            {
                throw Refuse("has a directory that is cut short");
            }

            if (ZipFields.U16(directory, position + 34) != 0)
            {
                throw Refuse("is split across more than one disk");
            }

            byte[] central = directory[position..(position + total)];
            long offset = ZipFields.U32(central, 42);
            if (offset == Max32)
            {
                offset = ZipFields.Zip64Offset(central) ?? throw Refuse("has a zip64 record that is damaged");
            }

            // The local data is measured from the central record, and checked against the next entry when the layout is placed.
            records.Add(new ZipRecord(index, central, offset, -1));
            position += total;
        }

        if (position != directory.Length)
        {
            throw Refuse("has data in its directory that is not an entry");
        }

        return records;
    }

    /// <summary>
    /// Places every entry between its neighbours. The first entry must start at the beginning of the file, and no entry may overlap the next one
    /// or the directory, so that nothing is left out of a copy. Each local header must have its signature, since shifted offsets fail here.
    /// </summary>
    private static IReadOnlyList<ZipRecord> Locate(Stream file, List<ZipRecord> records, long directoryOffset)
    {
        var sorted = records.OrderBy(record => record.LocalOffset).ToList();
        if (sorted.Count > 0 && sorted[0].LocalOffset != 0)
        {
            throw Refuse("has data before its first entry");
        }

        var placed = new ZipRecord[records.Count];
        for (int i = 0; i < sorted.Count; i++)
        {
            ZipRecord record = sorted[i];
            long end = i + 1 < sorted.Count ? sorted[i + 1].LocalOffset : directoryOffset;
            if (record.LocalOffset >= directoryOffset || end <= record.LocalOffset)
            {
                throw Refuse("has entries that overlap, or run into its directory");
            }

            if (end - record.LocalOffset < LocalHeaderSize)
            {
                throw Refuse("has entries that overlap");
            }

            byte[] header = ReadAt(file, record.LocalOffset, LocalHeaderSize);
            if (!header.AsSpan(0, 4).SequenceEqual(new byte[] { 0x50, 0x4B, 0x03, 0x04 }))
            {
                throw Refuse("has a local header without its signature, so its offsets do not point at its entries");
            }

            int nameLength = ZipFields.U16(header, 26);
            int extraLength = ZipFields.U16(header, 28);
            long headerEnd = record.LocalOffset + LocalHeaderSize + nameLength + extraLength;
            if (headerEnd > end)
            {
                throw Refuse("has entries that overlap");
            }

            // The compressed size is compared with the room before the next entry, so that no sum can overflow.
            long compressed = ZipFields.CompressedSize(record.Central);
            if (compressed < 0 || compressed > end - headerEnd)
            {
                throw Refuse("has entries that overlap");
            }

            long dataEnd = headerEnd + compressed;
            long ownEnd = dataEnd;
            if ((ZipFields.U16(record.Central, 8) & DataDescriptorFlag) != 0)
            {
                ownEnd = DescriptorEnd(file, dataEnd, end, record.Central, compressed);
            }

            placed[record.Index] = record with { LocalEnd = ownEnd };
        }

        return placed;
    }

    /// <summary>
    /// The end of the data descriptor that follows the data at <paramref name="dataEnd"/>. Writers differ: a descriptor may have a signature,
    /// and its sizes may be 32 or 64 bits. The form whose CRC and compressed size match the central record is taken. When none matches, the
    /// entry is kept up to <paramref name="limit"/>, the start of the next entry, so that no byte of it is lost.
    /// </summary>
    private static long DescriptorEnd(Stream file, long dataEnd, long limit, byte[] central, long compressed)
    {
        long room = limit - dataEnd;
        uint crc = (uint)ZipFields.U32(central, 16);
        byte[] bytes = ReadAt(file, dataEnd, (int)Math.Min(room, MaxDescriptorLength));
        long? first = null;
        foreach (int signature in new[] { 4, 0 })
        {
            foreach (bool wide in new[] { false, true })
            {
                int length = signature + 4 + (wide ? 16 : 8);
                if (length > room || (signature == 4 && !bytes.AsSpan(0, 4).SequenceEqual(DescriptorSignature)))
                {
                    continue;
                }

                if (ZipFields.U32(bytes, signature) != crc)
                {
                    continue;
                }

                long size = wide ? ZipFields.U64(bytes, signature + 4) : ZipFields.U32(bytes, signature + 4);
                if (size != compressed)
                {
                    continue;
                }

                // A small size has zeros in the high half of a 64-bit field, so the 32-bit form can match too. The form that ends where the
                // next entry starts is the one that is meant, so it is preferred; otherwise the first form that matches is taken.
                if (dataEnd + length == limit)
                {
                    return limit;
                }

                first ??= dataEnd + length;
            }
        }

        return first ?? limit;
    }

    private static byte[] ReadAt(Stream file, long offset, int count)
    {
        if (offset < 0 || count < 0 || offset + count > file.Length)
        {
            throw Refuse("has a part that lies outside the file");
        }

        var buffer = new byte[count];
        file.Position = offset;
        int filled = 0;
        while (filled < count)
        {
            int read = file.Read(buffer, filled, count - filled);
            if (read == 0)
            {
                throw Refuse("has a part that lies outside the file");
            }

            filled += read;
        }

        return buffer;
    }

    private static LayoutRefusedException Refuse(string reason) => new(reason);
}

/// <summary>Reads the little-endian fields of zip records, and the zip64 extra field of a central record.</summary>
internal static class ZipFields
{
    private const ushort Zip64ExtraId = 0x0001;

    internal static int U16(byte[] bytes, int at) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at, 2));

    internal static long U32(byte[] bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at, 4));

    internal static long U64(byte[] bytes, int at) => (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at, 8));

    /// <summary>
    /// The local data offset of a central record that holds it in the zip64 extra field, or null when the field is missing. The fields come
    /// in the order uncompressed size, compressed size, offset, each only when its 32-bit field is all ones.
    /// </summary>
    internal static long? Zip64Offset(byte[] central)
    {
        int nameLength = U16(central, 28);
        int extraLength = U16(central, 30);
        ReadOnlySpan<byte> extra = central.AsSpan(CentralHeaderSizeConst + nameLength, extraLength);
        if (!TryFindBlock(extra, Zip64ExtraId, out ReadOnlySpan<byte> block))
        {
            return null;
        }

        int at = 0;
        if (U32(central, 24) == ZipLayout.Max32)
        {
            at += 8;
        }

        if (U32(central, 20) == ZipLayout.Max32)
        {
            at += 8;
        }

        return at + 8 <= block.Length ? (long)BinaryPrimitives.ReadUInt64LittleEndian(block[at..]) : null;
    }

    /// <summary>The compressed size of a central record, from its zip64 field when the 32-bit one is all ones.</summary>
    internal static long CompressedSize(byte[] central)
    {
        long size = U32(central, 20);
        if (size != ZipLayout.Max32)
        {
            return size;
        }

        int nameLength = U16(central, 28);
        int extraLength = U16(central, 30);
        ReadOnlySpan<byte> extra = central.AsSpan(CentralHeaderSizeConst + nameLength, extraLength);
        if (!TryFindBlock(extra, Zip64ExtraId, out ReadOnlySpan<byte> block))
        {
            return size;
        }

        int at = U32(central, 24) == ZipLayout.Max32 ? 8 : 0;
        return at + 8 <= block.Length ? (long)BinaryPrimitives.ReadUInt64LittleEndian(block[at..]) : size;
    }

    /// <summary>Finds the first extra field block with an id, and gives its data. Blocks that are cut short are not found.</summary>
    internal static bool TryFindBlock(ReadOnlySpan<byte> extra, ushort id, out ReadOnlySpan<byte> data)
    {
        int at = 0;
        while (at + 4 <= extra.Length)
        {
            ushort blockId = BinaryPrimitives.ReadUInt16LittleEndian(extra[at..]);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(at + 2)..]);
            if (at + 4 + size > extra.Length)
            {
                break;
            }

            if (blockId == id)
            {
                data = extra.Slice(at + 4, size);
                return true;
            }

            at += 4 + size;
        }

        data = default;
        return false;
    }

    /// <summary>The length of the fixed part of a central record, before its name.</summary>
    private const int CentralHeaderSizeConst = 46;
}
