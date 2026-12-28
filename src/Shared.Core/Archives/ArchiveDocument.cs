namespace Shared.Core;

/// <summary>
/// An archive that is open in the archive tab: its file, its format, its listing and the changes that wait for a save. The document holds the
/// first reference to the store, and gives it back when it is disposed. Selections and content streams that are still open keep the contents
/// readable after that.
/// </summary>
/// <remarks>
/// The document is used on the UI thread. A save and a refresh take long, so each is split: a worker runs the blocking part on an immutable
/// snapshot, and the document adopts its result on the UI thread with a quick call. A result that is not adopted is disposed.
/// </remarks>
public sealed class ArchiveDocument : IDisposable
{
    private ArchiveStore _store;
    private ArchiveListing _base;
    private ArchiveEdits _edits = ArchiveEdits.None;
    private readonly Stack<ArchiveEdits> _undo = new();
    private readonly Stack<ArchiveEdits> _redo = new();

    // Counts every change of the document, so that a save or a refresh that started before it is not adopted.
    private int _generation;
    private bool _disposed;

    private ArchiveDocument(ArchiveStore store, ArchiveListing listing, string? readOnlyReason)
    {
        _store = store;
        _base = listing;
        Listing = listing;
        ReadOnlyReason = readOnlyReason;
    }

    /// <summary>The archive's file. After a save this is the same file, which has been replaced.</summary>
    public string Path => _store.FilePath;

    /// <summary>The format of the archive, outside any compression.</summary>
    public ArchiveFormat Format => _store.Format;

    /// <summary>
    /// The tree of the archive with the pending changes laid over it. It is replaced on every change, so a copy that was read before stays
    /// as it was.
    /// </summary>
    public ArchiveListing Listing { get; private set; }

    /// <summary>Why the archive cannot be changed, as a short sentence for the user, or null when it can be changed.</summary>
    public string? ReadOnlyReason { get; private set; }

    /// <summary>Whether there are changes that are not saved yet.</summary>
    public bool IsDirty => !_edits.IsEmpty;

    /// <summary>Whether <see cref="Undo"/> has a change to take back.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Whether <see cref="Redo"/> has a change to put back.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Opens the archive and reads its entries. It blocks, so it is run on a worker thread. A compressed tar is unpacked to a temporary folder
    /// first, which is removed when the last reference is given back.
    /// </summary>
    /// <param name="path">The archive's file.</param>
    /// <param name="cancellation">Stops the reading.</param>
    /// <param name="progress">
    /// Is told the bytes read of the compressed file and its length while a compressed tar is unpacked, or null. It is called on this thread.
    /// Other formats report nothing.
    /// </param>
    /// <exception cref="ArchiveException">The file is not an archive that termex reads, it is damaged, or it is protected by a password.</exception>
    /// <exception cref="OperationCanceledException">The reading was cancelled.</exception>
    /// <exception cref="IOException">The file or the temporary folder cannot be read or written.</exception>
    public static ArchiveDocument Open(string path, CancellationToken cancellation, Action<long, long>? progress = null) =>
        Open(path, cancellation, spillParent: null, progress);

    /// <summary>The open with the temporary folder's parent given, so that a test can use its own folder.</summary>
    internal static ArchiveDocument Open(string path, CancellationToken cancellation, string? spillParent, Action<long, long>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArchiveStore store = ArchiveStore.Open(path, cancellation, spillParent, progress);
        try
        {
            ArchiveListing listing = ArchiveListing.Build(store, cancellation);
            return new ArchiveDocument(store, listing, ArchiveSaver.ReadOnlyReasonOf(store));
        }
        catch
        {
            store.Release();
            throw;
        }
    }

    /// <summary>Whether the archive's file has changed, or is gone, since it was opened. The tab offers a refresh when it has.</summary>
    public bool ChangedOnDisk() => _store.ChangedOnDisk();

    /// <summary>
    /// Removes entries. Each path is removed with everything below it. A pending addition is dropped at once, and an entry of the archive is
    /// marked as deleted until the save, when it is still listed. A path that is not there, or is already deleted, is not counted.
    /// </summary>
    /// <param name="paths">The paths to remove. A path below another one given is removed with it.</param>
    /// <returns>The number of the given paths that became deleted.</returns>
    /// <exception cref="InvalidOperationException">The archive cannot be changed.</exception>
    public int Delete(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        RequireChangeable();
        var distinct = new HashSet<string>(paths, PathComparison.Comparer);

        // A path below another given path is removed with it. The root, the empty path, removes everything, so it is the only root when given.
        IEnumerable<string> roots = distinct.Contains(string.Empty)
            ? new[] { string.Empty }
            : distinct.Where(path => !ArchiveEdits.AncestorIn(path, distinct));

        var live = new HashSet<string>(PathComparison.Comparer);
        foreach (string path in roots)
        {
            if (Listing.Find(path) is { } node && node.Change != ArchiveChange.Deleted)
            {
                live.Add(path);
            }
        }

        ArchiveEdits next = _edits.WithoutAddedUnder(live);
        foreach (string path in live)
        {
            if (_base.Find(path) is not null)
            {
                next = next.WithRemoved(path);
            }
        }

        Change(next);
        return live.Count;
    }

    /// <summary>
    /// Adds the items to a folder of the archive. A folder over a folder merges. A file or link replaces a file or link of the same name. A
    /// file over a folder, a folder over a file, the archive itself, a name that this system does not allow and a link that leaves the
    /// archive are left out, and reported. The rest is added, with a folder before what is in it.
    /// </summary>
    /// <param name="folder">The folder to add to, with the empty path for the root.</param>
    /// <param name="addition">The items, as read from disk.</param>
    /// <exception cref="ArgumentException">The folder is not a folder of the archive.</exception>
    /// <exception cref="InvalidOperationException">The archive cannot be changed.</exception>
    public ArchiveAddResult Add(string folder, ArchiveAddition addition)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(addition);
        RequireChangeable();
        if (Listing.Find(folder) is not { Kind: ArchiveNodeKind.Folder })
        {
            throw new ArgumentException($"'{folder}' is not a folder of the archive.", nameof(folder));
        }

        string archiveFull = System.IO.Path.GetFullPath(_store.FilePath);
        bool backslash = Format.BackslashSeparates() || OperatingSystem.IsWindows();
        var refused = new List<FileJobError>(addition.Refused);
        var refusedFolders = new HashSet<string>(PathComparison.Comparer);
        var placed = new Dictionary<string, ArchiveNodeKind>(PathComparison.Comparer);
        ArchiveEdits next = _edits;
        int added = 0;
        int replaced = 0;
        foreach (ArchiveAddedItem item in addition.Items)
        {
            string path = folder.Length == 0 ? item.Path : folder + "/" + item.Path;
            string parent = ArchivePaths.Parent(path);
            string name = ArchivePaths.NameOf(path);

            // Everything below a refused folder is refused too, since it has no folder to go into.
            void Refuse(string reason)
            {
                refused.Add(new FileJobError(item.DiskPath, $"'{name}' {reason}"));
                MarkRefused(item, path, refusedFolders);
            }

            if (refusedFolders.Contains(parent))
            {
                Refuse($"is inside '{parent}', which is left out");
                continue;
            }

            if (ProblemWith(item, name, path, archiveFull, Format, backslash) is { } problem)
            {
                Refuse(problem);
                continue;
            }

            ArchiveNodeKind? existing = placed.TryGetValue(path, out ArchiveNodeKind placedKind) ? placedKind : LiveKind(path);
            if (existing == ArchiveNodeKind.Folder && item.Kind == ArchiveNodeKind.Folder)
            {
                continue;
            }

            if (existing == ArchiveNodeKind.Folder)
            {
                Refuse($"would replace the folder '{path}' in the archive");
                continue;
            }

            if (existing is not null && item.Kind == ArchiveNodeKind.Folder)
            {
                Refuse($"would replace the file '{path}' in the archive with a folder");
                continue;
            }

            if (!placed.ContainsKey(path))
            {
                if (existing is null)
                {
                    added++;
                }
                else
                {
                    replaced++;
                }
            }

            placed[path] = item.Kind;
            next = next.WithAdded(new ArchiveAddedItem(path, item.DiskPath, item.Kind, item.Size, item.ModifiedUtc, item.Mode, item.LinkTarget));
        }

        Change(next);
        return new ArchiveAddResult(added, replaced, refused);
    }

    /// <summary>Takes back the last change. It is kept for a redo.</summary>
    public void Undo()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_undo.Count == 0)
        {
            return;
        }

        _redo.Push(_edits);
        _edits = _undo.Pop();
        Rebuild();
    }

    /// <summary>Puts back the last change taken back by <see cref="Undo"/>.</summary>
    public void Redo()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_redo.Count == 0)
        {
            return;
        }

        _undo.Push(_edits);
        _edits = _redo.Pop();
        Rebuild();
    }

    /// <summary>
    /// Takes a snapshot of the pending changes, for a save on a worker thread. The snapshot holds the archive open, so it stays readable until
    /// it is disposed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The archive cannot be changed, or nothing is pending.</exception>
    public ArchiveSave BeginSave()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReadOnlyReason is not null)
        {
            throw new InvalidOperationException(ReadOnlyReason);
        }

        if (!IsDirty)
        {
            throw new InvalidOperationException("There is nothing to save.");
        }

        return new ArchiveSave(this, _store.Acquire(), _base, _edits, _generation);
    }

    /// <summary>
    /// Takes the result of a save, when nothing has changed since its snapshot. The archive now is the saved file, its pending changes are
    /// gone, and the undo history is cleared. A result that does not fit is not adopted, and the caller disposes it.
    /// </summary>
    /// <returns>Whether the result was adopted.</returns>
    public bool Adopt(ArchiveSaveResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_disposed || !result.BelongsTo(this, _generation))
        {
            return false;
        }

        ArchiveStore saved = result.TakeStore();
        ArchiveStore previous = _store;
        _store = saved;
        _base = result.Listing;
        _edits = ArchiveEdits.None;
        _undo.Clear();
        _redo.Clear();
        ReadOnlyReason = null;
        Listing = result.Listing;
        _generation++;
        previous.Release();
        return true;
    }

    /// <summary>
    /// Takes the result of a refresh, when nothing has changed since it was started. The pending changes are laid over the new tree, and an
    /// added item that no longer fits it is dropped; <see cref="ArchiveRefreshResult.LostAdditions"/> names those.
    /// </summary>
    /// <returns>Whether the result was adopted.</returns>
    public bool Adopt(ArchiveRefreshResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (_disposed || !result.BelongsTo(this, _generation))
        {
            return false;
        }

        ArchiveStore fresh = result.TakeStore();
        ArchiveStore previous = _store;
        _store = fresh;
        _base = result.Listing;
        ReadOnlyReason = result.ReadOnlyReason;
        result.LostAdditions = Rebuild();
        previous.Release();
        return true;
    }

    /// <summary>
    /// Makes a refresh on a worker thread: the archive's file is read again, and the pending changes are laid over the new tree. Adopting the
    /// result keeps the pending changes, so that they can be checked before the save.
    /// </summary>
    public ArchiveRefresh BeginRefresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ArchiveRefresh(this, _store.FilePath, _store.SpillParent, _generation);
    }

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

    /// <summary>A change of the pending state: it goes on the undo history, and the redo history is cleared.</summary>
    private void Change(ArchiveEdits next)
    {
        if (ReferenceEquals(next, _edits))
        {
            return;
        }

        _undo.Push(_edits);
        _redo.Clear();
        _edits = next;
        Rebuild();
    }

    /// <summary>
    /// Lays the pending state over the base. The state is first made to fit the base, so that undo and redo states that were made for an
    /// older base are fitted too. It returns the paths of the added items that were dropped by that.
    /// </summary>
    private IReadOnlyList<string> Rebuild()
    {
        _edits = _edits.Rebase(_base, out IReadOnlyList<string> lost);
        Listing = ArchiveListing.Apply(_base, _edits);
        _generation++;
        return lost;
    }

    private void RequireChangeable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (ReadOnlyReason is not null)
        {
            throw new InvalidOperationException(ReadOnlyReason);
        }
    }

    /// <summary>The kind of the entry at a path, when a folder or file of it is there and not deleted, or null.</summary>
    private ArchiveNodeKind? LiveKind(string path) =>
        Listing.Find(path) is { Change: not ArchiveChange.Deleted } node ? node.Kind : null;

    private static void MarkRefused(ArchiveAddedItem item, string path, HashSet<string> refusedFolders)
    {
        if (item.Kind == ArchiveNodeKind.Folder)
        {
            refusedFolders.Add(path);
        }
    }

    /// <summary>The reason an item cannot be added, which completes "'name' ...", or null when it can.</summary>
    private static string? ProblemWith(ArchiveAddedItem item, string name, string path, string archiveFull, ArchiveFormat format, bool backslash)
    {
        // The whole path is parsed as the archive's format reads it. A name that would not come back as it went in, such as a backslash in a
        // zip, or a path that is too long or too deep, is left out rather than written under another name.
        ArchivePath.Parsed parsed = ArchivePath.Parse(path, format.BackslashSeparates());
        if (parsed.Refusal is { } refusal)
        {
            return refusal;
        }

        if (string.Join('/', parsed.Parts) != path)
        {
            return "has a name that this archive format cannot hold as it is";
        }

        if (PathComparison.Comparer.Equals(item.DiskPath, archiveFull))
        {
            return "is the archive itself";
        }

        if (item.Kind == ArchiveNodeKind.Link)
        {
            int depth = path.Count(c => c == '/');
            if (ArchivePath.LinkTargetProblem(item.LinkTarget ?? string.Empty, backslash, depth) is { } problem)
            {
                return $"is a link that {problem}";
            }
        }

        return null;
    }
}

/// <summary>What an add did: the items added, the items that replaced an entry, and the items left out with the reason for each.</summary>
public sealed record ArchiveAddResult(int Added, int Replaced, IReadOnlyList<FileJobError> Refused);

/// <summary>
/// The blocking part of a refresh, to run on a worker thread. It holds no reference to the document, so it does not need the UI thread while it
/// runs.
/// </summary>
public sealed class ArchiveRefresh
{
    private readonly ArchiveDocument _owner;
    private readonly string _path;
    private readonly string _spillParent;
    private readonly int _generation;

    internal ArchiveRefresh(ArchiveDocument owner, string path, string spillParent, int generation)
    {
        _owner = owner;
        _path = path;
        _spillParent = spillParent;
        _generation = generation;
    }

    /// <summary>Reads the archive's file again. It blocks, so it runs on a worker thread.</summary>
    /// <exception cref="ArchiveException">The file is not an archive that termex reads now, or it is damaged.</exception>
    /// <exception cref="OperationCanceledException">The reading was cancelled.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public ArchiveRefreshResult Run(CancellationToken cancellation, Action<long, long>? progress = null)
    {
        ArchiveStore store = ArchiveStore.Open(_path, cancellation, _spillParent, progress);
        try
        {
            ArchiveListing listing = ArchiveListing.Build(store, cancellation);
            return new ArchiveRefreshResult(_owner, _generation, store, listing, ArchiveSaver.ReadOnlyReasonOf(store));
        }
        catch
        {
            store.Release();
            throw;
        }
    }
}

/// <summary>The result of a refresh, which the document adopts on its own thread, or which is disposed.</summary>
public sealed class ArchiveRefreshResult : IDisposable
{
    private readonly ArchiveDocument _owner;
    private readonly int _generation;
    private ArchiveStore? _store;

    internal ArchiveRefreshResult(ArchiveDocument owner, int generation, ArchiveStore store, ArchiveListing listing, string? readOnlyReason)
    {
        _owner = owner;
        _generation = generation;
        _store = store;
        Listing = listing;
        ReadOnlyReason = readOnlyReason;
    }

    /// <summary>
    /// The paths of the added items that the document dropped when this result was adopted, because the archive now has something at their
    /// path that they cannot replace, such as a folder where a file was added. It is empty until the result is adopted.
    /// </summary>
    public IReadOnlyList<string> LostAdditions { get; internal set; } = [];

    internal ArchiveListing Listing { get; }

    internal string? ReadOnlyReason { get; }

    internal bool BelongsTo(ArchiveDocument document, int generation) => ReferenceEquals(_owner, document) && _generation == generation && _store is not null;

    internal ArchiveStore TakeStore()
    {
        ArchiveStore store = _store ?? throw new InvalidOperationException("The result was already adopted or disposed.");
        _store = null;
        return store;
    }

    /// <summary>Gives back the store that the result holds, when it was not adopted. It is idempotent.</summary>
    public void Dispose()
    {
        _store?.Release();
        _store = null;
    }
}
