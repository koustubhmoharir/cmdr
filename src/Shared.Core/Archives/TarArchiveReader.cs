using System.Formats.Tar;

namespace Shared.Core;

/// <summary>
/// Reads the entries of a tar archive, plain or inside gzip, in order. Global extended headers, and the extended and long-name headers
/// that describe the entry after them, are not entries of their own and are skipped. Sparse files and the unknown types are kinds that
/// are not extracted.
/// </summary>
internal sealed class TarArchiveReader(Stream data, Stream file, string archiveName) : IArchiveReader
{
    private readonly TarReader _reader = new(data, leaveOpen: true);
    private TarEntry? _current;

    public Stream Content => _current?.DataStream ?? Stream.Null;

    public ArchiveEntry? Next()
    {
        while (true)
        {
            TarEntry? entry;
            try
            {
                entry = _reader.GetNextEntry(copyData: false);
                if (entry is null)
                {
                    // The tar ends before the gzip does. The rest is read too, since the gzip checksum is only checked at its end.
                    data.CopyTo(Stream.Null);
                }
            }
            catch (Exception ex) when (ex is not (ArchiveException or OperationCanceledException))
            {
                throw new ArchiveException($"'{archiveName}' is damaged, so termex cannot read all of its entries: {ex.Message}", ex);
            }

            _current = entry;
            if (entry is null)
            {
                return null;
            }

            if (entry.EntryType is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes
                or TarEntryType.LongLink or TarEntryType.LongPath)
            {
                continue;
            }

            return Describe(entry);
        }
    }

    public void Dispose()
    {
        _reader.Dispose();
        data.Dispose();
        file.Dispose();
    }

    private static ArchiveEntry Describe(TarEntry entry)
    {
        UnixFileMode? mode = entry.Mode == 0 ? null : entry.Mode;
        DateTime modified = entry.ModificationTime.UtcDateTime;
        switch (entry.EntryType)
        {
            case TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.File, entry.Length, modified, mode);

            case TarEntryType.Directory:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.Directory, 0, modified, mode);

            case TarEntryType.SymbolicLink:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.SymbolicLink, 0, modified, mode, LinkName: entry.LinkName);

            case TarEntryType.HardLink:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.HardLink, 0, modified, mode, LinkName: entry.LinkName);

            case TarEntryType.BlockDevice or TarEntryType.CharacterDevice or TarEntryType.Fifo:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.Other, 0, modified, mode,
                    OtherReason: "is a device or a pipe");

            case TarEntryType.SparseFile:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.Other, 0, modified, mode,
                    OtherReason: "is a sparse file, which termex does not extract");

            default:
                return new ArchiveEntry(entry.Name, ArchiveEntryKind.Other, 0, modified, mode,
                    OtherReason: "is of a kind that termex does not extract");
        }
    }
}
