namespace Shared.Core;

/// <summary>
/// The entries of a selection, as the extraction reads them. The folders and the links come first, from the listing, since they hold no
/// content. Then the files come in the order of the archive, from one pass that stops after the last of them. The hard links come last, since
/// they copy a file that is already written.
/// </summary>
internal sealed class ArchiveSelectionReader(
    ArchiveStore store,
    CancellationToken cancellation,
    IReadOnlyList<ArchiveEntry> ahead,
    IReadOnlyDictionary<ContentKey, ArchiveEntry> files,
    IReadOnlyList<ArchiveEntry> hardLinks) : IArchiveReader
{
    private readonly Dictionary<ContentKey, ArchiveEntry> _wanted = new(files);
    private ArchivePass? _pass;
    private int _aheadIndex;
    private int _hardLinkIndex;
    private Stream _content = Stream.Null;

    public Stream Content => _content;

    public ArchiveEntry? Next()
    {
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
        return _hardLinkIndex < hardLinks.Count ? hardLinks[_hardLinkIndex++] : null;
    }

    public void Dispose() => _pass?.Dispose();
}
