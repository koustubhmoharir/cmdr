using System.IO.Compression;
using System.Text;

namespace Shared.Core;

/// <summary>
/// Reads the entries of a zip archive in order. The unix mode and the kind of an entry come from the upper 16 bits of its external
/// attributes, as zip tools that run on unix write them. A symbolic link's target is its content, read here up to 4 KB.
/// </summary>
internal sealed class ZipArchiveReader : IArchiveReader
{
    private const int MaxLinkTarget = 4096;
    private const uint FileTypeMask = 0xF000;
    private const uint TypeDirectory = 0x4000;
    private const uint TypeRegular = 0x8000;
    private const uint TypeLink = 0xA000;
    private const uint PermissionMask = 0xFFF;

    private readonly ZipArchive _zip;
    private readonly string _archiveName;
    private readonly CancellationToken _cancellation;
    private int _index = -1;
    private Stream? _content;

    /// <summary>Opens the zip; the stream is closed by <see cref="Dispose"/>, or here when the zip cannot be read.</summary>
    /// <exception cref="ArchiveException">The central directory is damaged.</exception>
    internal ZipArchiveReader(FileStream stream, string archiveName, CancellationToken cancellation)
    {
        _archiveName = archiveName;
        _cancellation = cancellation;
        try
        {
            _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            // The list of entries is read on first use, and it can be damaged too.
            _ = _zip.Entries;
        }
        catch (InvalidDataException ex)
        {
            stream.Dispose();
            throw new ArchiveException($"'{archiveName}' is damaged, so termex cannot read its list of entries.", ex);
        }
    }

    public Stream Content => _content ?? Stream.Null;

    public ArchiveEntry? Next()
    {
        CloseContent();
        _index++;
        if (_index >= _zip.Entries.Count)
        {
            return null;
        }

        _cancellation.ThrowIfCancellationRequested();
        ZipArchiveEntry entry = _zip.Entries[_index];
        try
        {
            return Describe(entry);
        }
        catch (InvalidDataException ex)
        {
            throw new ArchiveException($"'{entry.FullName}' in '{_archiveName}' is damaged: {ex.Message}", ex);
        }
    }

    public void Dispose()
    {
        CloseContent();
        _zip.Dispose();
    }

    private ArchiveEntry Describe(ZipArchiveEntry entry)
    {
        if (entry.IsEncrypted)
        {
            throw new ArchiveException($"'{_archiveName}' is protected by a password, which termex cannot open.");
        }

        // The high 16 bits hold the unix mode, and 0 means that the archive does not say.
        uint unixMode = unchecked((uint)entry.ExternalAttributes) >> 16;
        uint type = unixMode & FileTypeMask;
        string raw = entry.FullName;
        UnixFileMode? mode = (unixMode & PermissionMask) == 0 ? null : (UnixFileMode)(unixMode & PermissionMask);
        DateTime modified = entry.LastWriteTime.UtcDateTime;

        // A name that ends in a slash is a folder, whatever the mode says.
        if (raw.EndsWith('/') || raw.EndsWith('\\') || type == TypeDirectory)
        {
            return new ArchiveEntry(raw, ArchiveEntryKind.Directory, 0, modified, mode);
        }

        if (type == TypeLink)
        {
            return LinkEntry(entry, modified, mode);
        }

        if (type is 0 or TypeRegular)
        {
            _content = new VerifiedEntryStream(entry.Open(), _archiveName, raw, entry.Length, entry.Crc32);
            return new ArchiveEntry(raw, ArchiveEntryKind.File, entry.Length, modified, mode);
        }

        return new ArchiveEntry(raw, ArchiveEntryKind.Other, entry.Length, modified, mode,
            OtherReason: "is a device, a pipe or a socket");
    }

    private ArchiveEntry LinkEntry(ZipArchiveEntry entry, DateTime modified, UnixFileMode? mode)
    {
        if (entry.Length > MaxLinkTarget)
        {
            return new ArchiveEntry(entry.FullName, ArchiveEntryKind.SymbolicLink, entry.Length, modified, mode,
                Unusable: "has a target longer than 4 KB");
        }

        using var target = new MemoryStream();
        using (Stream content = new VerifiedEntryStream(entry.Open(), _archiveName, entry.FullName, entry.Length, entry.Crc32))
        {
            content.CopyTo(target);
        }

        string text = Encoding.UTF8.GetString(target.ToArray());
        return new ArchiveEntry(entry.FullName, ArchiveEntryKind.SymbolicLink, entry.Length, modified, mode, LinkName: text);
    }

    private void CloseContent()
    {
        _content?.Dispose();
        _content = null;
    }
}
