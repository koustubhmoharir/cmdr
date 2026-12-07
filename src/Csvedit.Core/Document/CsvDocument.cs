using System.Security.Cryptography;
using Csvedit.Core.Csv;
using Shared.Core;

namespace Csvedit.Core.Document;

/// <summary>
/// An open CSV file as a document: the base (the file, or a snapshot of it taken at the first edit), its record index and page cache,
/// the edit overlay over them, and the save. UI thread only, except the background work of <see cref="SaveAsync"/> and the index scan,
/// which post their results through the <c>post</c> delegate given to <see cref="Open"/>.
/// </summary>
/// <remarks>
/// The stat (<see cref="FileStat"/>) of the file is taken at open and at each save. An edit compares the file's stat with it before
/// taking the snapshot; <see cref="CheckDisk"/> compares it again on request. The check is by stat, not by content: the content of a
/// large file is not hashed on each check.
/// </remarks>
public sealed partial class CsvDocument : IDisposable
{
    private readonly Action<Action> _post;
    private readonly DocumentOptions _options;

    // Cancelled by Dispose: it stops a running save (the write is cancelled at its next write, so the file is left as it was).
    private readonly CancellationTokenSource _lifetime = new();

    // The stat of the file as the base was read: at open, and at each save (the saved file).
    private FileStat _stat;

    private BaseState _state;
    private string? _tempFolder;
    private bool _busy;
    private bool _disposed;

    // Increments whenever the base changes (a snapshot, a save), so that Version differs across base changes.
    private long _baseVersion;

    private CsvDocument(string path, CsvLayout layout, Action<Action> post, DocumentOptions options, FileStat stat, BaseState state)
    {
        Path = path;
        Layout = layout;
        _post = post;
        _options = options;
        _stat = stat;
        _state = state;
    }

    /// <summary>The full path of the file.</summary>
    public string Path { get; }

    /// <summary>The layout the file is read and written with.</summary>
    public CsvLayout Layout { get; }

    /// <summary>Where the data rows of the current base start (the header and the skipped lines before them).</summary>
    public DataStart Start => _state.Start;

    /// <summary>The record index of the current base. Complete when the scan has read the whole file.</summary>
    public RecordIndex Index => _state.Index;

    /// <summary>
    /// The rows, for reading (the grid's <c>Fields</c>, <c>Cell</c>, …). Changes go through <see cref="Edit"/>, which takes the
    /// snapshot first; the overlay itself is not handed out.
    /// </summary>
    public IDocumentRows Rows => _state.Overlay;

    // The live overlay: changed only through Edit, Undo and Redo.
    private Overlay Overlay => _state.Overlay;

    /// <summary>The document rows: the base rows indexed so far and the inserted ones.</summary>
    public int RowCount => Overlay.RowCount;

    /// <summary>True when the document differs from the file it was read from (see <see cref="Overlay.IsDirty"/>).</summary>
    public bool IsDirty => Overlay.IsDirty;

    /// <summary>True while a save runs. Edits, undo and redo are refused meanwhile.</summary>
    public bool IsBusy => _busy;

    /// <summary>
    /// Changes with every change of the overlay, and with every change of the base (a snapshot or a save): a view that holds a version
    /// knows whether what it shows is still current.
    /// </summary>
    public long Version => (_baseVersion << 32) + Overlay.Version;

    /// <summary>The exception that stopped the index scan (a read error), or null.</summary>
    public Exception? Failure => Index.Failure;

    /// <summary>
    /// Opens a file. The stat is taken before the file is read, so a change made after it is seen by the next edit or check.
    /// The index scan starts in the background; the grid shows rows as the scan posts them.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="layout">How the file is read.</param>
    /// <param name="post">Runs an action on the UI thread (the index scan posts its batches with it).</param>
    /// <param name="options">The limits and temp folder; the defaults when null.</param>
    /// <exception cref="IOException">The file cannot be opened or its stat read (a folder, say).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
    public static CsvDocument Open(string path, CsvLayout layout, Action<Action> post, DocumentOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(post);
        options ??= new DocumentOptions();
        CheckOptions(options);

        FileStat stat = ReadStat(path);
        var source = new FileSource(path);
        DataStart start = FindStart(source, layout);
        BaseState state = StartBase(source, layout, start, post, options);
        return new CsvDocument(path, layout, post, options, stat, state);
    }

    /// <summary>
    /// Changes the document through an operation on its overlay (one undo step, or nothing when the operation changes nothing). Before the
    /// first change of a document whose base is still the file, the file is copied as a snapshot: if the file has changed since it was
    /// read, <see cref="FileChangedException"/> is thrown and nothing is changed. <see cref="CsvEditException"/> from the operation
    /// propagates, with nothing changed by it.
    /// </summary>
    /// <exception cref="InvalidOperationException">A save is running, or the document is disposed.</exception>
    /// <exception cref="FileChangedException">The file changed on disk before the snapshot could be taken.</exception>
    /// <exception cref="IOException">The snapshot could not be copied.</exception>
    public void Edit(Action<Overlay> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ThrowIfUnusable();
        if (_state.Source is FileSource) TakeSnapshot();
        operation(Overlay);
    }

    /// <summary>Undoes the last operation of the overlay. False when there is nothing to undo.</summary>
    /// <exception cref="InvalidOperationException">A save is running, or the document is disposed.</exception>
    public bool Undo()
    {
        ThrowIfUnusable();
        return Overlay.Undo();
    }

    /// <summary>Redoes the last undone operation. False when there is nothing to redo.</summary>
    /// <exception cref="InvalidOperationException">A save is running, or the document is disposed.</exception>
    public bool Redo()
    {
        ThrowIfUnusable();
        return Overlay.Redo();
    }

    /// <summary>
    /// Compares the file with the stat of the base (at open or the last save): <see cref="DiskChange.Deleted"/> when it is missing,
    /// <see cref="DiskChange.Changed"/> when the stat differs (identity, length or write time), else <see cref="DiskChange.Unchanged"/>.
    /// The content is not compared: a touch that keeps the content reports Changed. Hashing a large file on each check is not an option.
    /// </summary>
    /// <exception cref="IOException">The file's stat cannot be read (it is a folder now, say).</exception>
    public DiskChange CheckDisk()
    {
        ThrowIfDisposed();
        FileStat now = ReadStat(Path);
        if (now.Length < 0) return DiskChange.Deleted;
        return now == _stat ? DiskChange.Unchanged : DiskChange.Changed;
    }

    /// <summary>Closes the document: stops the index scan and any save, closes the page cache and the snapshot, and deletes the temp folder.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _state.Dispose();
        if (_tempFolder is not null)
        {
            try
            {
                Directory.Delete(_tempFolder, recursive: true);
            }
            catch (IOException)
            {
                // Left behind: it is in the temp area of this program.
            }
            catch (UnauthorizedAccessException)
            {
                // Left behind, as for IOException.
            }
        }
    }

    /// <summary>Takes the snapshot of the file as the base: copies it to memory or a temp file, then switches the base to the copy.</summary>
    private void TakeSnapshot()
    {
        if (ReadStat(Path) != _stat) throw new FileChangedException(Path);

        IByteSource snapshot = _stat.Length <= _options.MemorySnapshotLimit && _stat.Length <= Array.MaxLength
            ? CopyToMemory()
            : CopyToTempFile();

        // The copy must be as long as the file was, and the file must not have changed while it was copied.
        if (snapshot.Length != _stat.Length || ReadStat(Path) != _stat)
        {
            snapshot.Dispose();
            throw new FileChangedException(Path);
        }

        PageCache cache;
        try
        {
            cache = new PageCache(snapshot, Layout.Format, _state.Index, _options.PageBudgetChars);
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }

        // The offsets of the index are the same in the copy: it holds the same bytes.
        _state.SwitchBase(snapshot, cache);
        _baseVersion++;
    }

    private byte[] CopyToMemoryBytes()
    {
        var bytes = new byte[_stat.Length];
        using Stream stream = _state.Source.OpenRead();
        try
        {
            stream.ReadExactly(bytes);
        }
        catch (EndOfStreamException)
        {
            throw new FileChangedException(Path);
        }

        if (stream.ReadByte() != -1) throw new FileChangedException(Path);
        return bytes;
    }

    private IByteSource CopyToMemory() => new MemorySource(CopyToMemoryBytes());

    private IByteSource CopyToTempFile()
    {
        string target = System.IO.Path.Combine(TempFolder(), Guid.NewGuid().ToString("N") + ".csv");
        var temp = new TempFileSource(target);
        try
        {
            using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (Stream stream = _state.Source.OpenRead())
            {
                stream.CopyTo(destination);
            }
        }
        catch
        {
            temp.Dispose();
            throw;
        }

        return temp;
    }

    /// <summary>The per-document folder for snapshot files, created on first use: TempRoot/&lt;random 12 hex&gt;.</summary>
    private string TempFolder()
    {
        _tempFolder ??= System.IO.Path.Combine(_options.TempRoot, Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant());
        Directory.CreateDirectory(_tempFolder);
        return _tempFolder;
    }

    private void ThrowIfUnusable()
    {
        ThrowIfDisposed();
        if (_busy) throw new InvalidOperationException("A save is running.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>The stat of a file; the folder and read failures of <see cref="FileStat.Read"/> become IOExceptions.</summary>
    private static FileStat ReadStat(string path)
    {
        try
        {
            return FileStat.Read(path);
        }
        catch (TextFileException ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    /// <summary>Where the data rows of a source start, read with the layout.</summary>
    private static DataStart FindStart(IByteSource source, CsvLayout layout)
    {
        using Stream stream = source.OpenRead();
        return DataStart.Find(stream, layout);
    }

    /// <summary>A base with its index scan started in the background and its page cache open.</summary>
    private static BaseState StartBase(IByteSource source, CsvLayout layout, DataStart start, Action<Action> post, DocumentOptions options)
    {
        var index = new RecordIndex(start);
        var cache = new PageCache(source, layout.Format, index, options.PageBudgetChars);
        var scan = new CancellationTokenSource();
        try
        {
            _ = RecordIndex.BuildAsync(source, layout.Format, start, index, post, scan.Token);
        }
        catch
        {
            cache.Dispose();
            scan.Dispose();
            throw;
        }

        return new BaseState(source, start, index, cache, scan);
    }

    private static void CheckOptions(DocumentOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(options.TempRoot);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MemorySnapshotLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(options.PageBudgetChars);
    }

    /// <summary>
    /// What the document's rows are read from: a source, the index over it, the page cache, the scan and the overlay over them. A
    /// snapshot or a save makes a new one (a save replaces it; a snapshot switches the source and the cache of this one).
    /// </summary>
    private sealed class BaseState : IDisposable
    {
        public BaseState(IByteSource source, DataStart start, RecordIndex index, PageCache cache, CancellationTokenSource scan)
        {
            Source = source;
            Start = start;
            Index = index;
            Cache = cache;
            Scan = scan;
            Overlay = new Overlay(new IndexRows(this));
        }

        public IByteSource Source { get; private set; }

        public DataStart Start { get; }

        public RecordIndex Index { get; }

        public PageCache Cache { get; private set; }

        public CancellationTokenSource Scan { get; }

        public Overlay Overlay { get; }

        /// <summary>Switches the rows to another source with its own cache; the old cache is closed. The index's offsets stay valid.</summary>
        public void SwitchBase(IByteSource source, PageCache cache)
        {
            PageCache old = Cache;
            Source = source;
            Cache = cache;
            old.Dispose();
        }

        /// <summary>Stops the scan and closes the cache and the source (which deletes a temp file).</summary>
        public void Dispose()
        {
            Scan.Cancel();
            Scan.Dispose();
            Cache.Dispose();
            Source.Dispose();
        }
    }

    /// <summary>The base rows of the overlay: the index's count and fields, read through the current cache.</summary>
    private sealed class IndexRows(BaseState owner) : IBaseRows
    {
        public int RowCount => owner.Index.RowCount;

        public CsvRecord Record(int row) => owner.Cache.Record(row);

        public CsvRecord? Header => owner.Start.Header;

        public int MaxFieldCount => owner.Index.MaxFieldCount;
    }
}
