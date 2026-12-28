namespace Shared.Core;

/// <summary>
/// The entries of a selection, as the extraction reads them. The folders and the links come first, from the listing, since they hold no
/// content. Then the files come in the order of the archive, from one pass that stops after the last of them. The hard links follow, since
/// they copy a file that is already written. The pending additions come last, read from disk; no pass over the archive is opened for them.
/// </summary>
internal sealed class ArchiveSelectionReader(
    ArchiveStore store,
    CancellationToken cancellation,
    IReadOnlyList<ArchiveEntry> ahead,
    IReadOnlyDictionary<ContentKey, ArchiveEntry> files,
    IReadOnlyList<ArchiveEntry> hardLinks,
    IReadOnlyList<ArchiveAddedSelection> added) : IArchiveReader
{
    private readonly Dictionary<ContentKey, ArchiveEntry> _wanted = new(files);
    private ArchivePass? _pass;
    private ArchiveFile? _opened;
    private int _aheadIndex;
    private int _hardLinkIndex;
    private int _addedIndex;
    private Stream _content = Stream.Null;

    public Stream Content => _content;

    public ArchiveEntry? Next()
    {
        _opened?.Dispose();
        _opened = null;
        if (_aheadIndex < ahead.Count)
        {
            _content = Stream.Null;
            return ahead[_aheadIndex++];
        }

        while (_wanted.Count > 0)
        {
            _pass ??= new ArchivePass(store, cancellation);
            ArchiveEntry entry = _pass.Next(out int occurrence) ?? throw store.Changed();
            if (_wanted.Remove(new ContentKey(entry.RawName, occurrence), out ArchiveEntry? file))
            {
                if (entry.Kind != ArchiveEntryKind.File)
                {
                    throw store.Changed();
                }

                _content = _pass.Content;
                return file;
            }
        }

        _content = Stream.Null;
        if (_hardLinkIndex < hardLinks.Count)
        {
            return hardLinks[_hardLinkIndex++];
        }

        if (_addedIndex < added.Count)
        {
            ArchiveAddedSelection item = added[_addedIndex++];
            _content = Open(item);
            return item.Entry;
        }

        return null;
    }

    /// <summary>
    /// Opens a pending addition's file. It must still be a regular file, which is never opened when it is a pipe, and it must have the size it
    /// had when the selection was made. The stream is kept by the reader, and is disposed when it moves on.
    /// </summary>
    private ArchiveFile Open(ArchiveAddedSelection item)
    {
        string name = ArchivePaths.NameOf(item.Entry.RawName);
        if (!ArchiveAddition.IsRegularFile(item.DiskPath))
        {
            throw new ArchiveException($"'{name}' is gone, or is no longer a regular file, so it cannot be copied out.");
        }

        ArchiveFile file = new(item.DiskPath, cancellation);
        if (file.Length != item.Size)
        {
            file.Dispose();
            throw new ArchiveException($"'{name}' changed since it was selected, so it cannot be copied out.");
        }

        _opened = file;
        return file;
    }

    public void Dispose()
    {
        _opened?.Dispose();
        _pass?.Dispose();
    }
}
