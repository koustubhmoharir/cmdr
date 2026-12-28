using System.Formats.Tar;
using System.Text;

namespace Shared.Core;

/// <summary>
/// One entry of a tar archive as its blocks have it: the extended headers that describe it, and the entry's own header and data, with the
/// data padded to a block. <see cref="Start"/> is the first block, and <see cref="End"/> is the block after the padded data, so the bytes from
/// <see cref="Start"/> to <see cref="End"/> are the entry as it was written.
/// </summary>
/// <remarks>
/// A global extended header stands alone (<see cref="IsGlobal"/>) and is always kept. An entry with no header of its own, which only ends the
/// archive's extended headers, has <see cref="Type"/> null and is kept too.
/// </remarks>
internal sealed record TarGroup(
    long Start,
    long End,
    bool IsGlobal,
    TarEntryType? Type,
    string Name,
    string? LinkName,
    long DataOffset,
    long DataLength,
    UnixFileMode Mode,
    DateTimeOffset ModificationTime);

/// <summary>
/// The entries of a plain tar archive, found block by block, and checked against what <see cref="TarReader"/> reads: the same entries, with the
/// same data. A tar that does not match is refused with a <see cref="LayoutRefusedException"/>, since its entries could not be copied as they are.
/// </summary>
internal sealed class TarLayout
{
    private const int Block = 512;
    private const int NameOffset = 0;
    private const int SizeOffset = 124;
    private const int SizeLength = 12;
    private const int TypeOffset = 156;
    private const long MaxExtendedHeader = 16 * 1024 * 1024;

    private TarLayout(IReadOnlyList<TarGroup> groups)
    {
        Groups = groups;
    }

    /// <summary>The entries in the order of the archive.</summary>
    internal IReadOnlyList<TarGroup> Groups { get; }

    /// <summary>Reads the layout of a plain tar, which must be a file that can be read again.</summary>
    /// <exception cref="LayoutRefusedException">The blocks do not match what the tar reader reads, or a header is damaged.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    internal static TarLayout Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        List<RawGroup> raw = Walk(file);
        List<TarEntry> read = ReadEntries(file);
        var real = read.Where(entry => !IsExtended(entry.EntryType)).ToList();
        var realRaw = raw.Where(group => group.IsReal).ToList();
        if (real.Count != realRaw.Count)
        {
            throw new LayoutRefusedException("has blocks that do not match the entries that termex reads");
        }

        var groups = new List<TarGroup>(raw.Count);
        int next = 0;
        foreach (RawGroup group in raw)
        {
            if (!group.IsReal)
            {
                groups.Add(new TarGroup(group.Start, group.End, group.IsGlobal, null, string.Empty, null, 0, 0, default, DateTimeOffset.UnixEpoch));
                continue;
            }

            TarEntry entry = real[next++];
            if (group.DataLength > 0 && (entry.DataOffset != group.DataOffset || entry.Length != group.DataLength))
            {
                throw new LayoutRefusedException("has blocks that do not match the entries that termex reads");
            }

            groups.Add(new TarGroup(group.Start, group.End, false, entry.EntryType, entry.Name, entry.LinkName,
                group.DataOffset, group.DataLength, entry.Mode, entry.ModificationTime));
        }

        return new TarLayout(groups);
    }

    /// <summary>
    /// Reads the headers in order, and works out where each entry's data is. A pax header's size overrides the size of the entry after it. A
    /// block of zeros ends the archive.
    /// </summary>
    private static List<RawGroup> Walk(FileStream file)
    {
        var groups = new List<RawGroup>();
        long length = file.Length;
        long position = 0;
        long groupStart = -1;
        long? paxSize = null;
        var block = new byte[Block];
        while (position + Block <= length)
        {
            ReadExactly(file, position, block);
            if (block.AsSpan().IndexOfAnyExcept((byte)0) < 0)
            {
                break;
            }

            byte type = block[TypeOffset] == 0 ? (byte)'0' : block[TypeOffset];
            long size = ParseNumber(block.AsSpan(SizeOffset, SizeLength)) ?? throw new LayoutRefusedException("has a header whose size is damaged");
            long dataOffset = position + Block;
            if (type == 'x' || type == 'g' || type == 'L' || type == 'K')
            {
                byte[] data = ReadData(file, dataOffset, size);
                long end = Next(dataOffset, size);
                if (type == 'g')
                {
                    groups.Add(new RawGroup(position, end, IsReal: false, IsGlobal: true, DataOffset: 0, DataLength: 0));
                }
                else
                {
                    if (groupStart < 0)
                    {
                        groupStart = position;
                    }

                    if (type == 'x')
                    {
                        paxSize = PaxSize(data) ?? paxSize;
                    }
                }

                position = end;
                continue;
            }

            long dataLength = paxSize ?? size;
            paxSize = null;
            long start = groupStart >= 0 ? groupStart : position;
            long entryEnd = Next(dataOffset, dataLength);
            groups.Add(new RawGroup(start, entryEnd, IsReal: true, IsGlobal: false, DataOffset: dataOffset, DataLength: dataLength));
            groupStart = -1;
            position = entryEnd;
        }

        if (groupStart >= 0)
        {
            groups.Add(new RawGroup(groupStart, position, IsReal: false, IsGlobal: false, DataOffset: 0, DataLength: 0));
        }

        return groups;
    }

    private static List<TarEntry> ReadEntries(FileStream file)
    {
        var entries = new List<TarEntry>();
        file.Position = 0;
        try
        {
            using var reader = new TarReader(file, leaveOpen: true);
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(copyData: false)) is not null)
            {
                entries.Add(entry);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or EndOfStreamException or IOException and not FileNotFoundException)
        {
            throw new LayoutRefusedException("has blocks that do not match the entries that termex reads");
        }

        return entries;
    }

    private static bool IsExtended(TarEntryType type) =>
        type is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes or TarEntryType.LongLink or TarEntryType.LongPath;

    /// <summary>The offset after the data of an entry, padded to a block. It is refused when the data runs past the file.</summary>
    private static long Next(long dataOffset, long dataLength)
    {
        if (dataLength < 0 || dataLength > long.MaxValue - 2 * Block)
        {
            throw new LayoutRefusedException("has an entry that is cut short");
        }

        long padded = (dataLength + Block - 1) / Block * Block;
        return dataOffset + padded;
    }

    /// <summary>
    /// The data of an extended header, which is read whole. A header larger than this is refused before anything is allocated for it, since a
    /// damaged size could otherwise ask for gigabytes.
    /// </summary>
    private static byte[] ReadData(FileStream file, long offset, long length)
    {
        if (length > MaxExtendedHeader)
        {
            throw new LayoutRefusedException("has an extended header that is too large");
        }

        if (length < 0 || offset + length > file.Length)
        {
            throw new LayoutRefusedException("has an entry that is cut short");
        }

        var data = new byte[length];
        ReadExactly(file, offset, data);
        return data;
    }

    private static void ReadExactly(FileStream file, long offset, byte[] buffer)
    {
        file.Position = offset;
        int filled = 0;
        while (filled < buffer.Length)
        {
            int read = file.Read(buffer, filled, buffer.Length - filled);
            if (read == 0)
            {
                throw new LayoutRefusedException("has an entry that is cut short");
            }

            filled += read;
        }
    }

    /// <summary>A number in a header field: octal digits, or base-256 when the first byte has its high bit set. Null when it is damaged.</summary>
    internal static long? ParseNumber(ReadOnlySpan<byte> field)
    {
        if ((field[0] & 0x80) != 0)
        {
            if ((field[0] & 0x40) != 0)
            {
                return null;
            }

            long value = field[0] & 0x3F;
            for (int i = 1; i < field.Length; i++)
            {
                if (value > (long.MaxValue >> 8))
                {
                    return null;
                }

                value = (value << 8) | field[i];
            }

            return value;
        }

        int at = 0;
        while (at < field.Length && (field[at] == ' ' || field[at] == 0))
        {
            at++;
        }

        long number = 0;
        for (; at < field.Length && field[at] >= '0' && field[at] <= '7'; at++)
        {
            if (number > (long.MaxValue >> 3))
            {
                return null;
            }

            number = number * 8 + (field[at] - '0');
        }

        return number;
    }

    /// <summary>The size in a pax header's records, when it has one. A record is "length key=value" followed by a newline.</summary>
    private static long? PaxSize(byte[] data)
    {
        int at = 0;
        while (at < data.Length)
        {
            int space = Array.IndexOf(data, (byte)' ', at);
            if (space < 0 || !int.TryParse(Encoding.ASCII.GetString(data, at, space - at), out int recordLength) || recordLength <= 0 || at + recordLength > data.Length)
            {
                return null;
            }

            string record = Encoding.UTF8.GetString(data, space + 1, at + recordLength - space - 2);
            if (record.StartsWith("size=", StringComparison.Ordinal) && long.TryParse(record.AsSpan(5), out long size) && size >= 0)
            {
                return size;
            }

            at += recordLength;
        }

        return null;
    }

    /// <summary>A group as the walk found it, before it is paired with the tar reader's entry.</summary>
    private sealed record RawGroup(long Start, long End, bool IsReal, bool IsGlobal, long DataOffset, long DataLength);
}
