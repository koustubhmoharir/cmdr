namespace Shared.Core;

/// <summary>
/// An archive that is open in the archive tab: its file, its format and its listing. The document holds the first reference to the store, and
/// gives it back when it is disposed. Selections and content streams that are still open keep the contents readable after that.
/// </summary>
public sealed class ArchiveDocument : IDisposable
{
    private readonly ArchiveStore _store;
    private bool _disposed;

    private ArchiveDocument(ArchiveStore store, ArchiveListing listing)
    {
        _store = store;
        Listing = listing;
    }

    /// <summary>The archive's file, as it was opened.</summary>
    public string Path => _store.FilePath;

    /// <summary>The format of the archive, outside any compression.</summary>
    public ArchiveFormat Format => _store.Format;

    /// <summary>The tree of the archive.</summary>
    public ArchiveListing Listing { get; }

    /// <summary>
    /// Opens the archive and reads its entries. It blocks, so it is run on a worker thread. A compressed tar is unpacked to a temporary folder
    /// first, which is removed when the last reference is given back.
    /// </summary>
    /// <param name="path">The archive's file.</param>
    /// <param name="cancellation">Stops the reading.</param>
    /// <exception cref="ArchiveException">The file is not an archive that termex reads, it is damaged, or it is protected by a password.</exception>
    /// <exception cref="OperationCanceledException">The reading was cancelled.</exception>
    /// <exception cref="IOException">The file or the temporary folder cannot be read or written.</exception>
    public static ArchiveDocument Open(string path, CancellationToken cancellation) => Open(path, cancellation, spillParent: null);

    /// <summary>The open with the temporary folder's parent given, so that a test can use its own folder.</summary>
    internal static ArchiveDocument Open(string path, CancellationToken cancellation, string? spillParent)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArchiveStore store = ArchiveStore.Open(path, cancellation, spillParent);
        try
        {
            return new ArchiveDocument(store, ArchiveListing.Build(store, cancellation));
        }
        catch
        {
            store.Release();
            throw;
        }
    }

    /// <summary>Whether the archive's file has changed, or is gone, since it was opened. The tab offers a refresh when it has.</summary>
    public bool ChangedOnDisk() => _store.ChangedOnDisk();

    /// <summary>Gives back the document's reference. It is idempotent.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _store.Release();
    }
}
