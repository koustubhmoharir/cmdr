using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Common;
using SharpCompress.Common.Rar;
using SharpCompress.Readers;
using SharpCompress.Readers.Rar;

namespace Shared.Core;

/// <summary>
/// Reads the entries of a rar archive, one file or the parts of a split one, with SharpCompress, behind <see cref="IArchiveReader"/>. The list
/// of entries is enough for a scan. The forward reader checks the CRC-32 or the BLAKE2 of each file itself, and the random access list does
/// not, so the scan reads no content, and an extraction reads all of it through the forward reader. A rar 4 link keeps its target as content,
/// so a scan that meets one reads the content too. The list and the forward reader each have their own open files, since the library
/// reads from the start of a stream.
/// </summary>
internal sealed class RarArchiveReader : IArchiveReader
{
    private readonly string _name;
    private readonly CancellationToken _cancellation;
    private readonly List<IDisposable> _owned = [];
    private readonly IRarArchive _archive;
    private readonly IReadOnlyList<IEntry> _listed;
    private readonly IReader? _forward;
    private int _index = -1;
    private int _forwardCount;
    private IEntry? _current;
    private Stream? _content;

    /// <param name="paths">The files of the archive in order, from part 1. The files are closed by <see cref="Dispose"/>, or here when the archive cannot be opened.</param>
    /// <param name="forward">Whether the content is read in a forward pass, as an extraction does.</param>
    internal RarArchiveReader(IReadOnlyList<string> paths, string archiveName, CancellationToken cancellation, bool forward)
    {
        _name = archiveName;
        _cancellation = cancellation;
        try
        {
            _archive = RarArchive.OpenArchive(OpenFiles(paths), new ReaderOptions { LeaveStreamOpen = true });
            _owned.Add(_archive);
            _listed = _archive.Entries.Cast<IEntry>().ToList();
            if (forward || _listed.Any(IsLinkContent))
            {
                _forward = RarReader.OpenReader(OpenFiles(paths), new ReaderOptions { LeaveStreamOpen = true });
                _owned.Add(_forward);
            }
        }
        catch (Exception ex)
        {
            Dispose();
            throw ArchiveErrors.Translate(ex, archiveName, cancellation);
        }
    }

    public Stream Content
    {
        get
        {
            if (_content is null)
            {
                if (_forward is null || _current is not { } entry)
                {
                    return Stream.Null;
                }

                _content = Guard(() => new VerifiedEntryStream(_forward.OpenEntryStream(), _name, entry.Key ?? string.Empty, entry.Size, crc: null));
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
        foreach (IDisposable owned in _owned)
        {
            try
            {
                owned.Dispose();
            }
            catch (Exception)
            {
                // Closing skips what is left of an entry; a failure there has been reported already, or is of no use now.
            }
        }

        _owned.Clear();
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

        uint attributes = unchecked((uint)((entry as RarEntry)?.Attrib ?? 0));
        UnixFileMode? mode = RarAttributes.Mode(attributes);
        DateTime? modified = LibraryEntry.ToUtc(entry.LastModifiedTime);
        if (entry is RarEntry { IsRedir: true } redirect)
        {
            // A redirection names its target; it has no content. A hard link copies the file it names, which must come before it.
            ArchiveEntryKind kind = RarAttributes.RedirectKind(attributes);
            return new ArchiveEntry(key, kind, 0, modified, mode, LinkName: redirect.RedirTargetName);
        }

        if (entry.IsDirectory || RarAttributes.KindOf(attributes) == ArchiveEntryKind.Directory)
        {
            return new ArchiveEntry(key, ArchiveEntryKind.Directory, 0, modified, mode);
        }

        if (RarAttributes.KindOf(attributes) == ArchiveEntryKind.SymbolicLink)
        {
            if (entry.Size > LibraryEntry.MaxLinkTarget)
            {
                return new ArchiveEntry(key, ArchiveEntryKind.SymbolicLink, entry.Size, modified, mode, Unusable: "has a target longer than 4 KB");
            }

            string? target = forward ? ReadLinkTarget(entry) : null;
            return new ArchiveEntry(key, ArchiveEntryKind.SymbolicLink, entry.Size, modified, mode, LinkName: target);
        }

        if (forward)
        {
            _current = entry;
        }

        return new ArchiveEntry(key, ArchiveEntryKind.File, entry.Size, modified, mode);
    }

    private string ReadLinkTarget(IEntry entry)
    {
        IReader reader = _forward!;
        return LibraryEntry.ReadTarget(reader.OpenEntryStream(), _name, entry.Key ?? string.Empty, entry.Size, crc: null);
    }

    /// <summary>Whether an entry is a rar 4 link, whose target is its content, so that a scan must read it.</summary>
    private static bool IsLinkContent(IEntry entry) =>
        !entry.IsDirectory && entry is RarEntry { IsRedir: false } rar && RarAttributes.IsLinkMode(unchecked((uint)(rar.Attrib ?? 0)));

    private List<ArchiveFile> OpenFiles(IReadOnlyList<string> paths)
    {
        var files = new List<ArchiveFile>(paths.Count);
        foreach (string path in paths)
        {
            var file = new ArchiveFile(path, _cancellation);
            _owned.Add(file);
            files.Add(file);
        }

        return files;
    }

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
