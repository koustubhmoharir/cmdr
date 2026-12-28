namespace Shared.Core;

/// <summary>
/// The forward pass over an archive that every read of its contents goes through: the content of one file, and the copy of a selection.
/// It counts how often each name has occurred, so that an entry is known by its raw name and its occurrence, as the listing knows it.
/// </summary>
/// <remarks>
/// A pass holds the archive open until it is disposed. The holder keeps the store referenced for as long as the pass is needed.
/// </remarks>
internal sealed class ArchivePass : IDisposable
{
    private readonly ArchiveStore _store;
    private readonly CancellationToken _cancellation;
    private readonly OpenedArchive _opened;
    private readonly Dictionary<string, int> _occurrences = new(StringComparer.Ordinal);

    /// <exception cref="ArchiveException">The archive changed on disk, or it is damaged.</exception>
    internal ArchivePass(ArchiveStore store, CancellationToken cancellation)
    {
        store.RequireUnchanged();
        _store = store;
        _cancellation = cancellation;
        _opened = ArchiveOpener.Open(store.WorkingPath, cancellation, forward: true);
        if (_opened.Format != store.WorkingFormat)
        {
            _opened.Dispose();
            throw store.Changed();
        }
    }

    /// <summary>The content of the entry last returned by <see cref="Next"/>. It is valid until the next call to <see cref="Next"/>.</summary>
    internal Stream Content => _opened.Reader.Content;

    /// <summary>The next entry, or null at the end. The occurrence is that of the entry's name, counted from 1.</summary>
    internal ArchiveEntry? Next(out int occurrence)
    {
        _cancellation.ThrowIfCancellationRequested();
        ArchiveEntry? entry = _opened.Reader.Next();
        if (entry is null)
        {
            occurrence = 0;
            return null;
        }

        occurrence = _occurrences.TryGetValue(entry.RawName, out int seen) ? seen + 1 : 1;
        _occurrences[entry.RawName] = occurrence;
        return entry;
    }

    /// <summary>Moves the pass on to the entry with the key, and returns it, with its content next in <see cref="Content"/>.</summary>
    /// <exception cref="ArchiveException">The pass ends before the entry, so the archive changed since the listing was made.</exception>
    internal ArchiveEntry SeekTo(ContentKey key)
    {
        ArchiveEntry? entry;
        while ((entry = Next(out int occurrence)) is not null)
        {
            if (occurrence == key.Occurrence && entry.RawName == key.RawName)
            {
                return entry;
            }
        }

        throw _store.Changed();
    }

    public void Dispose() => _opened.Dispose();
}
