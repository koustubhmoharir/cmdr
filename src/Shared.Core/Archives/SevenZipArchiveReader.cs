using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Common.SevenZip;
using SharpCompress.Readers;

namespace Shared.Core;

/// <summary>
/// Reads the entries of a 7z archive with SharpCompress, behind <see cref="IArchiveReader"/>. The list of entries is enough for a scan, which
/// then reads no content. When a link's target is stored as content, the scan goes through the content too, as an extraction always does. The
/// library does not check the CRC-32 of content, so the content is checked here, and so is the count of entries of the two passes.
/// </summary>
internal sealed class SevenZipArchiveReader : IArchiveReader
{
    private const uint UnixExtension = 0x8000;
    private const uint TypeMask = 0xF000;
    private const uint TypeDirectory = 0x4000;
    private const uint TypeLink = 0xA000;
    private const uint TypeFile = 0x8000;
    private const uint PermissionMask = 0xFFF;

    private readonly ArchiveFile _file;
    private readonly string _name;
    private readonly CancellationToken _cancellation;
    private readonly IArchive _archive;
    private readonly IReadOnlyList<IEntry> _listed;
    private readonly IReader? _forward;
    private int _index = -1;
    private int _forwardCount;
    private IEntry? _current;
    private Stream? _content;

    /// <param name="file">The archive's file. It is closed by <see cref="Dispose"/>, or here when the archive cannot be opened.</param>
    /// <param name="forward">Whether the content is read in a forward pass, as an extraction does. A scan does not need it.</param>
    internal SevenZipArchiveReader(ArchiveFile file, string archiveName, CancellationToken cancellation, bool forward)
    {
        _file = file;
        _name = archiveName;
        _cancellation = cancellation;
        IArchive? archive = null;
        try
        {
            archive = SevenZipArchive.OpenArchive(file, new ReaderOptions { LeaveStreamOpen = true });
            IReadOnlyList<IEntry> listed = archive.Entries.Cast<IEntry>().ToList();
            IReader? reader = forward || listed.Any(IsLink) ? archive.ExtractAllEntries() : null;
            _archive = archive;
            _listed = listed;
            _forward = reader;
        }
        catch (Exception ex)
        {
            archive?.Dispose();
            file.Dispose();
            throw ArchiveErrors.Translate(ex, archiveName, cancellation);
        }
    }

    public Stream Content
    {
        get
        {
            if (_content is null)
            {
                if (_forward is not { } reader || _current is not { } entry)
                {
                    return Stream.Null;
                }

                _content = Guard(() => new VerifiedEntryStream(reader.OpenEntryStream(), _name, entry.Key ?? string.Empty, entry.Size, CrcOf(entry)));
            }

            return _content;
        }
    }

    public ArchiveEntry? Next()
    {
        CloseContent();
        _current = null;
        return Guard(() => _forward is null ? NextListed() : NextForward(_forward));
    }

    public void Dispose()
    {
        CloseContent();
        try
        {
            _forward?.Dispose();
        }
        catch (Exception)
        {
            // Closing a reader skips what is left of its entry; a failure there has been reported already.
        }

        _archive.Dispose();
        _file.Dispose();
    }

    private ArchiveEntry? NextListed()
    {
        _index++;
        return _index < _listed.Count ? Describe(_listed[_index], forward: false) : null;
    }

    private ArchiveEntry? NextForward(IReader reader)
    {
        if (!reader.MoveToNextEntry())
        {
            int listed = _archive.Entries.Count();
            if (listed != _forwardCount)
            {
                throw new ArchiveException($"'{_name}' is damaged: its list has {listed:N0} entries, but its contents have {_forwardCount:N0}.");
            }

            return null;
        }

        _forwardCount++;
        return Describe(reader.Entry, forward: true);
    }

    /// <summary>The entry as the planner needs it. A link's target is read here, while its content is current, when it is in the forward pass.</summary>
    private ArchiveEntry Describe(IEntry entry, bool forward)
    {
        string key = entry.Key ?? string.Empty;
        if (entry.IsEncrypted && entry.Size > 0)
        {
            throw new ArchiveException($"'{_name}' is protected by a password, which termex cannot open.");
        }

        uint? attributes = Attributes(entry);
        uint? unix = attributes is { } value && (value & UnixExtension) != 0 ? value >> 16 : null;
        UnixFileMode? mode = unix is { } bits && (bits & PermissionMask) != 0 ? (UnixFileMode)(bits & PermissionMask) : null;
        DateTime? modified = LibraryEntry.ToUtc(entry.LastModifiedTime);
        uint type = unix is { } full ? full & TypeMask : 0;
        if (entry.IsDirectory || type == TypeDirectory)
        {
            return new ArchiveEntry(key, ArchiveEntryKind.Directory, 0, modified, mode);
        }

        if (type == TypeLink)
        {
            if (entry.Size > LibraryEntry.MaxLinkTarget)
            {
                return new ArchiveEntry(key, ArchiveEntryKind.SymbolicLink, entry.Size, modified, mode, Unusable: "has a target longer than 4 KB");
            }

            string? target = forward ? ReadLinkTarget(entry) : null;
            return new ArchiveEntry(key, ArchiveEntryKind.SymbolicLink, entry.Size, modified, mode, LinkName: target);
        }

        if (type is 0 or TypeFile)
        {
            if (forward)
            {
                _current = entry;
            }

            return new ArchiveEntry(key, ArchiveEntryKind.File, entry.Size, modified, mode);
        }

        return new ArchiveEntry(key, ArchiveEntryKind.Other, entry.Size, modified, mode, OtherReason: "is a device, a pipe or a socket");
    }

    private string ReadLinkTarget(IEntry entry)
    {
        IReader reader = _forward!;
        return LibraryEntry.ReadTarget(reader.OpenEntryStream(), _name, entry.Key ?? string.Empty, entry.Size, CrcOf(entry));
    }

    /// <summary>The CRC-32 of the content, or null when the archive does not have one: a stored zero with content is none.</summary>
    private static uint? CrcOf(IEntry entry) => entry.Crc == 0 && entry.Size > 0 ? null : (uint)entry.Crc;

    private static bool IsLink(IEntry entry) =>
        !entry.IsDirectory && Attributes(entry) is { } value && (value & UnixExtension) != 0 && ((value >> 16) & TypeMask) == TypeLink;

    /// <summary>The attributes of a 7z entry, where the library has them: the unix mode is in the upper 16 bits when the bit 0x8000 is set.</summary>
    private static uint? Attributes(IEntry entry) =>
        entry is SevenZipEntry sevenZip && sevenZip.ExtendedAttrib is { } value ? unchecked((uint)value) : null;

    /// <summary>
    /// Closes the content of the entry. A closed entry that was not read to its end is skipped by the library, which may then find the damage
    /// that the reading has already reported, so a failure here is not raised again.
    /// </summary>
    private void CloseContent()
    {
        try
        {
            _content?.Dispose();
        }
        catch (Exception)
        {
            // The content was left unread after a failure, which has been reported already, or after a cancel, which the next read reports.
        }

        _content = null;
    }

    private T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ArchiveException))
        {
            throw ArchiveErrors.Translate(ex, _name, _cancellation);
        }
    }
}
