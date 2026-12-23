using System.Security.Cryptography;
using Csvedit.Core.Csv;
using Csvedit.Core.Formulas;
using Shared.Core;

namespace Csvedit.Core.Document;

/// <summary>
/// An open CSV file as a document: its generations (the current one, and the older and newer ones of the undo history across
/// consolidations and bulk operations), the save and the consolidation. UI thread only, except the background work of
/// <see cref="SaveAsync"/>, <see cref="ConsolidateAsync"/>, <see cref="TransformAsync{T}"/>, the index scan and the content hash taken at
/// open, which post their results through the <c>post</c> delegate given to <see cref="Open"/>.
/// </summary>
/// <remarks>
/// The stat (<see cref="FileStat"/>) of the file is taken at open and at each save. An edit compares the file's stat with it before
/// taking the snapshot; <see cref="CheckDisk"/> compares it again on request. A stat that differs is confirmed by the content: a file of
/// at most <see cref="DocumentOptions.ContentCheckLimit"/> bytes with the same length is hashed (SHA-256, as <c>TextFile</c> does), so that a
/// touch that keeps the content is not a change. The hash of the base is valid only for the stat it was taken with. A larger file is
/// compared by its stat alone.
/// </remarks>
public sealed partial class CsvDocument : IDisposable
{
    /// <summary>The note set when an undo lands in a generation whose edits were dropped from memory.</summary>
    private const string DiskNote = "Undo history was shortened to save disk space.";

    /// <summary>The note set when the redo history is dropped to keep the memory within its limit.</summary>
    private const string FutureNote = "Redo history was shortened to save memory.";

    private readonly Action<Action> _post;
    private readonly DocumentOptions _options;
    private readonly long _diskBudget;

    // Cancelled by Dispose: it stops a running save or generation write (the write is cancelled at its next write, so the file is left as it was).
    private readonly CancellationTokenSource _lifetime = new();

    // The stat of the file as the base was read: at open, and at each save (the saved file).
    private FileStat _stat;

    // The stat of the indexed file, independent of the user's accepted disk state.
    private FileStat _fileBaseStat;

    // The SHA-256 of the base's content, with the stat it was taken with. It is used only while that stat is _stat (see ConfirmTouch).
    private (FileStat Stat, byte[] Sha256)? _contentHash;

    // The generation being edited, the older ones (undo, most recent last) and the newer ones (redo, nearest last).
    private Generation _current;
    private readonly List<Generation> _past = [];
    private readonly List<Generation> _future = [];

    private TempFolder? _tempFolder;
    private readonly object _tempLock = new();
    private long _formulaTempBytes;
    private bool _busy;
    private bool _disposed;

    // Increments whenever the base or the generation changes, so that Version differs across those changes.
    private long _baseVersion;

    private CsvDocument(string path, CsvLayout layout, Action<Action> post, DocumentOptions options, long diskBudget, FileStat stat, Generation current)
    {
        Path = path;
        Layout = layout;
        _post = post;
        _options = options;
        _diskBudget = diskBudget;
        _stat = stat;
        _fileBaseStat = stat;
        _current = current;
        TrackStructure();
    }

    /// <summary>The full path of the file.</summary>
    public string Path { get; }

    /// <summary>
    /// The layout the file is read and written with. Its <see cref="CsvLayout.SkipLines"/> is the skipped line count of the file as last saved
    /// or opened: a save that replaces the skipped lines sets it to their number of lines (see <see cref="SaveAsync"/>).
    /// </summary>
    public CsvLayout Layout { get; private set; }

    /// <summary>Where the data rows of the current generation's base start (the header and the skipped lines before them).</summary>
    public DataStart Start => _current.Start;

    /// <summary>The record index of the current generation's base. Complete when the scan has read the whole file.</summary>
    public RecordIndex Index => _current.Index;

    /// <summary>
    /// The rows, for reading (the grid's <c>Fields</c>, <c>Cell</c>, …). Changes go through <see cref="Edit"/>, which takes the
    /// snapshot first; the overlay itself is not handed out.
    /// </summary>
    public IDocumentRows Rows => Overlay;

    /// <summary>
    /// The text of the skipped lines as it is written: the overlay's text when they are edited, else the base's bytes from the byte order mark
    /// to the data start, decoded with the layout's encoding. The newline the save adds is not part of it.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The document is disposed.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public string SkippedText()
    {
        ThrowIfDisposed();
        if (Overlay.SkippedText is { } edited)
        {
            return edited;
        }

        int bom = CsvFile.BomLength(Layout.Encoding);
        long length = Start.SkippedEnd - bom;
        if (length <= 0)
        {
            return string.Empty;
        }

        var bytes = new byte[length];
        using Stream stream = _current.Source.OpenRead();
        stream.Position = bom;
        stream.ReadExactly(bytes);
        return TextEncoding(Layout.Encoding).GetString(bytes);
    }

    // The live overlay of the current generation: changed through edits, undo and redo.
    private Overlay Overlay => _current.Overlay!;

    /// <summary>Gets the original value of a revertible edited base cell; null means the original field was missing.</summary>
    public bool TryGetOriginalCell(int row, int column, out string? original) => Overlay.TryGetOriginalCell(row, column, out original);

    /// <summary>True when a visible base row has a revertible edit in the file column.</summary>
    public bool CanRevertColumn(int column) => Overlay.CanRevertColumn(column);

    /// <summary>The formula columns of the current generation, including its formula edits.</summary>
    public FormulaSet Formulas => Overlay.Formulas;

    /// <summary>The formula mode for the file base installed at open or save. Unsaved documents use full mode.</summary>
    public FormulaMode FormulaMode => _fileBaseStat.Length <= _options.MemorySnapshotLimit ? FormulaMode.Full : FormulaMode.Basic;

    /// <summary>The limits used for background formula evaluation.</summary>
    internal DocumentOptions Options => _options;

    /// <summary>The document rows: the base rows indexed so far and the inserted ones.</summary>
    public int RowCount => Overlay.RowCount;

    /// <summary>
    /// True when the document differs from the file it was read from: the current generation is not the file's (an earlier
    /// consolidation or bulk operation, not undone back to the file), or its overlay differs from its base.
    /// </summary>
    public bool IsDirty => !_current.IsFileBase || Overlay.IsDirty;

    /// <summary>True while a save or a generation write runs. Edits, undo and redo are refused meanwhile.</summary>
    public bool IsBusy => _busy;

    /// <summary>True when the current overlay is above its budget: the document should be consolidated before the next large edit.</summary>
    public bool NeedsConsolidation => Overlay.OverBudget;

    /// <summary>
    /// What the last undo, redo or generation change did that the user should know: an undo that went back over several edits at
    /// once, or undo history dropped for disk space. Null when there is nothing to report. Cleared by every edit, undo and redo.
    /// </summary>
    public string? LastNote { get; private set; }

    /// <summary>
    /// Changes with every change of the overlay, and with every change of the base or the generation (a snapshot, a save, a consolidation,
    /// an undo across generations): a view that holds a version knows whether what it shows is still current.
    /// </summary>
    public long Version => (_baseVersion << 32) + Overlay.Version;

    /// <summary>Gets the monotonic version of row positions and bulk content replacements.</summary>
    public long StructureVersion { get; private set; }

    /// <summary>Gets the last explicitly committed formula set until a history step changes it.</summary>
    internal FormulaSet? LastCommittedFormulas { get; private set; }

    /// <summary>
    /// Gives the place of the view's cursor, or null. It is asked when a change is made, undone or redone, before the view follows; the
    /// step keeps it.
    /// </summary>
    public Func<CellPlace?>? Cursor { get; set; }

    /// <summary>
    /// Where the last <see cref="Undo"/> or <see cref="Redo"/> puts the cursor: after an undo where it was when the change was made, after a
    /// redo where it was before the undo. Null when that is not known.
    /// </summary>
    public CellPlace? CursorAfterStep { get; private set; }

    /// <summary>Connects the current overlay: its structural steps are counted, and its steps keep the cursor's place.</summary>
    private void TrackStructure()
    {
        Overlay.StructureChanged = () => StructureVersion++;
        Overlay.Cursor = () => Cursor?.Invoke();
    }

    // Takes the place that the step into a transformed generation kept, and leaves the present one for the way back.
    private void SwapPlace(Generation transformed, CellPlace? present)
    {
        CursorAfterStep = transformed.Place;
        transformed.Place = present;
    }

    // The last snapshot taken, and what it was taken from: it is returned again while none of those has changed.
    private DocumentSnapshot? _snapshot;
    private Generation? _snapshotGeneration;
    private long _snapshotVersion = -1;
    private int _snapshotPages = -1;

    /// <summary>
    /// The document's rows as an immutable <see cref="DocumentSnapshot"/> for reading on another thread (the search). The snapshot holds the
    /// overlay's capture, a copy of the index's pages so far and the source: the rows it reads are those of the document now, and an index
    /// still scanning contributes only the pages read so far. The last snapshot is returned again while <see cref="Version"/>, the generation and
    /// the page count are unchanged. UI thread only.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The document is disposed.</exception>
    public DocumentSnapshot Snapshot()
    {
        ThrowIfDisposed();
        Generation state = _current;
        long version = Version;
        int pages = state.Index.Pages.Count;
        if (_snapshot is not null && _snapshotGeneration == state && _snapshotVersion == version && _snapshotPages == pages)
        {
            return _snapshot;
        }

        // The capture and the copy are taken together on the UI thread, so the open piece ends at the copied pages' row count.
        OverlayCapture capture = Overlay.Capture();
        IndexPage[] copy = state.Index.Pages.ToArray();
        _snapshot = new DocumentSnapshot(version, capture, copy, state.Source, Layout.Format, Formulas);
        _snapshotGeneration = state;
        _snapshotVersion = version;
        _snapshotPages = pages;
        return _snapshot;
    }

    /// <summary>The exception that stopped the index scan (a read error), or null.</summary>
    public Exception? Failure => Index.Failure;

    /// <summary>
    /// True when a read of the file itself failed: the base is still the file as it was read, and a page could not be read in full because the
    /// file changed on disk after it was indexed. The row that could not be read is shown as malformed, with the reason that the file changed,
    /// and is not cached, so the next read tries the file again. Nothing is written from such a row: every edit, save, consolidation and
    /// transform takes the snapshot of the file first, and the snapshot throws <see cref="FileChangedException"/> when the file changed.
    /// The app checks the disk when this is true. A base that is a snapshot (a copy) does not read the file, so the flag
    /// is false for it; a new document (a reopen) starts with it false.
    /// </summary>
    public bool ReadFailed => _current.ReadFailed;

    /// <summary>
    /// Opens a file. The stat is taken before the file is read, so a change made after it is seen by the next edit or check.
    /// The index scan starts in the background; the grid shows rows as the scan posts them. Stale temp folders under
    /// <see cref="DocumentOptions.TempRoot"/> (those whose owner is gone) are deleted first.
    /// </summary>
    /// <param name="path">The full path of the file.</param>
    /// <param name="layout">How the file is read.</param>
    /// <param name="post">Runs an action on the UI thread (the index scan posts its batches with it).</param>
    /// <param name="options">The limits and temp folder; the defaults when null.</param>
    /// <param name="initialFormulas">The session formulas to carry over, or null to start with an empty set.</param>
    /// <exception cref="IOException">The file cannot be opened or its stat read (a folder, say).</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file is denied.</exception>
    public static CsvDocument Open(string path, CsvLayout layout, Action<Action> post, DocumentOptions? options = null, FormulaSet? initialFormulas = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(post);
        options ??= new DocumentOptions();
        CheckOptions(options);

        TempFolder.CleanupStale(options.TempRoot);
        long diskBudget = options.DiskBudgetBytes ?? DefaultDiskBudget(options.TempRoot);
        FileStat stat = ReadStat(path);
        var source = new FileSource(path);
        DataStart start = FindStart(source, layout);
        Generation current = StartGeneration(source, layout, start, post, options, initialFormulas ?? FormulaSet.Empty, isFileBase: true);
        var document = new CsvDocument(path, layout, post, options, diskBudget, stat, current);
        document.StartContentHash();
        return document;
    }

    /// <summary>
    /// Creates the document of a file that does not exist yet: an unsaved document, dirty from the start, whose file is written by the first save
    /// (<see cref="SaveAsync"/>). Its base is one empty line of the layout's newline, which is one row with one empty field, so that the grid has
    /// a cursor; the base is not the file, so undo has nothing to undo and the row is not an edit. The stat is <see cref="FileStat.Missing"/>, so
    /// <see cref="CheckDisk"/> reports the file as unchanged until something creates it.
    /// </summary>
    /// <param name="path">The full path of the file to create.</param>
    /// <param name="layout">How the file is written. A new file has no header and no skipped lines.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    /// <param name="options">The limits and temp folder; the defaults when null.</param>
    /// <exception cref="ArgumentException">The layout has a header or skipped lines.</exception>
    public static CsvDocument CreateNew(string path, CsvLayout layout, Action<Action> post, DocumentOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(post);
        if (layout.HasHeader || layout.SkipLines != 0)
        {
            throw new ArgumentException("A new file has no header and no skipped lines.", nameof(layout));
        }

        options ??= new DocumentOptions();
        CheckOptions(options);

        TempFolder.CleanupStale(options.TempRoot);
        long diskBudget = options.DiskBudgetBytes ?? DefaultDiskBudget(options.TempRoot);
        var source = new MemorySource(TextEncoding(layout.Encoding).GetBytes(layout.Newline));
        CsvFormat format = layout.Format;
        DataStart start;
        RecordIndex index;
        using (Stream stream = source.OpenRead())
        {
            start = DataStart.Find(stream, layout);
            index = RecordIndex.Build(stream, format, start);
        }

        var scan = new CancellationTokenSource();
        Generation current;
        try
        {
            current = new Generation(source, start, 0, index, scan, isFileBase: false, format, options, FormulaSet.Empty);
        }
        catch
        {
            scan.Dispose();
            throw;
        }

        return new CsvDocument(path, layout, post, options, diskBudget, FileStat.Missing, current);
    }

    /// <summary>
    /// Changes the document through an operation on its overlay (one undo step, or nothing when the operation changes nothing). Before the
    /// first change of a document whose base is still the file, the file is copied as a snapshot: if the file has changed since it was
    /// read, <see cref="FileChangedException"/> is thrown and nothing is changed. <see cref="CsvEditException"/> from the operation
    /// propagates, with nothing changed by it. A change drops the redo across generations (see <see cref="Redo"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">A save or a generation write is running, or the document is disposed.</exception>
    /// <exception cref="FileChangedException">The file changed on disk before the snapshot could be taken.</exception>
    /// <exception cref="IOException">The snapshot could not be copied.</exception>
    public void Edit(Action<Overlay> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ThrowIfUnusable();
        LastNote = null;
        if (_current.Source is FileSource) TakeSnapshot();

        long before = Overlay.Version;
        operation(Overlay);
        if (Overlay.Version != before) DropFuture();
    }

    /// <summary>Applies a new formula set as one undo step and drops redo. This leaves the file base and CSV edits as they were.</summary>
    /// <exception cref="InvalidOperationException">A save or a generation write is running, or the document is disposed.</exception>
    public void EditFormulas(FormulaSet next)
    {
        ArgumentNullException.ThrowIfNull(next);
        ThrowIfUnusable();
        if (next == Formulas) return;

        LastNote = null;
        Overlay.EditFormulas(next);
        LastCommittedFormulas = next;
        DropFuture();
    }

    /// <summary>
    /// Undoes the last operation of the current generation; when there is none, goes back to the previous generation (its last step is
    /// undone with it, or, when its edits were dropped from memory, it lands at its start and <see cref="LastNote"/> says how many edits
    /// that was). False when there is nothing to undo.
    /// </summary>
    /// <exception cref="InvalidOperationException">A save or a generation write is running, or the document is disposed.</exception>
    public bool Undo()
    {
        ThrowIfUnusable();
        LastNote = null;
        CursorAfterStep = null;
        FormulaSet before = Formulas;
        if (Overlay.Undo())
        {
            CursorAfterStep = Overlay.StepPlace;
            if (Formulas != before) LastCommittedFormulas = null;
            return true;
        }

        // The boundary of a Transformed generation is a step of its own: crossing it is the undo. The boundary of a Consolidated one is
        // invisible (the previous generation ends where it starts), so the undo goes on into the previous generation: its last step, or
        // its start when it was collapsed. A generation with nothing to undo is passed the same way.
        Generation leaving = _current;
        for (int i = _past.Count - 1; i >= 0; i--)
        {
            Generation target = _past[i];
            int crossings = _past.Count - i;
            if (leaving.IsTransformed) return MoveToPast(crossings, stepInTarget: false);
            if (target.Overlay is null)
            {
                if (target.CollapsedSteps > 0) return MoveToPast(crossings, stepInTarget: false);
            }
            else if (target.Overlay.CanUndo)
            {
                return MoveToPast(crossings, stepInTarget: true);
            }

            leaving = target;
        }

        return false;
    }

    /// <summary>
    /// Redoes the last undone operation of the current generation; when there is none, goes forward to the next generation (the one undone
    /// last). False when there is nothing to redo.
    /// </summary>
    /// <exception cref="InvalidOperationException">A save or a generation write is running, or the document is disposed.</exception>
    public bool Redo()
    {
        ThrowIfUnusable();
        LastNote = null;
        CursorAfterStep = null;
        FormulaSet before = Formulas;
        if (Overlay.Redo())
        {
            CursorAfterStep = Overlay.StepPlace;
            if (Formulas != before) LastCommittedFormulas = null;
            return true;
        }

        // As for Undo: a Transformed boundary is the step; a Consolidated one is crossed invisibly and the redo goes on into that
        // generation's first step. A generation with nothing to redo is passed the same way; when nothing is found, nothing moves.
        for (int i = _future.Count - 1; i >= 0; i--)
        {
            Generation target = _future[i];
            int crossings = _future.Count - i;
            if (target.IsTransformed) return MoveToFuture(crossings, stepInTarget: false);
            if (target.Overlay is { } overlay && overlay.CanRedo) return MoveToFuture(crossings, stepInTarget: true);
        }

        return false;
    }

    /// <summary>
    /// Goes back over <paramref name="crossings"/> generation boundaries: the generations passed go to the newer list, and the last of them
    /// (<c>_past[^crossings]</c>) becomes current at its end. With <paramref name="stepInTarget"/>, one step of its overlay is undone too.
    /// A landing in a collapsed generation (its edits gone from memory) sets <see cref="LastNote"/>.
    /// </summary>
    private bool MoveToPast(int crossings, bool stepInTarget)
    {
        FormulaSet before = Formulas;
        CellPlace? present = Cursor?.Invoke();
        Generation target = _past[^crossings];
        bool collapsed = target.IsCollapsed;
        int steps = target.CollapsedSteps;
        for (int n = 0; n < crossings; n++)
        {
            if (_current.IsTransformed) StructureVersion++;
            Generation previous = _past[^1];
            _past.RemoveAt(_past.Count - 1);
            _current.Deactivate();
            _future.Add(_current);
            _current = previous;
        }

        _current.Activate();
        TrackStructure();
        _baseVersion++;
        if (stepInTarget)
        {
            Overlay.Undo();
            CursorAfterStep = Overlay.StepPlace;
        }
        else if (_future[^1].IsTransformed)
        {
            SwapPlace(_future[^1], present);
        }

        if (!stepInTarget && collapsed && steps > 0)
        {
            if (target.CollapsedStructuralSteps) StructureVersion++;
            LastNote = UndoNote(steps);
        }

        if (Formulas != before) LastCommittedFormulas = null;
        EnforceMemory();
        return true;
    }

    /// <summary>
    /// Goes forward over <paramref name="crossings"/> generation boundaries: the generations passed go to the older list, and the last of
    /// them (<c>_future[^crossings]</c>) becomes current. With <paramref name="stepInTarget"/>, one redo step of its overlay is redone too.
    /// </summary>
    private bool MoveToFuture(int crossings, bool stepInTarget)
    {
        FormulaSet before = Formulas;
        CellPlace? present = Cursor?.Invoke();
        for (int n = 0; n < crossings; n++)
        {
            Generation next = _future[^1];
            _future.RemoveAt(_future.Count - 1);
            if (next.IsTransformed || _current.CollapsedStructuralSteps) StructureVersion++;
            _current.Deactivate();
            _past.Add(_current);
            _current = next;
        }

        _current.Activate();
        TrackStructure();
        _baseVersion++;
        if (stepInTarget)
        {
            Overlay.Redo();
            CursorAfterStep = Overlay.StepPlace;
        }
        else
        {
            SwapPlace(_current, present);
        }

        if (Formulas != before) LastCommittedFormulas = null;
        EnforceMemory();
        EnforceDisk();
        return true;
    }

    /// <summary>
    /// Compares the file with the stat of the base (at open or the last save): <see cref="DiskChange.Deleted"/> when it is missing,
    /// <see cref="DiskChange.Changed"/> when the stat differs (identity, length or write time) and the content differs too, else
    /// <see cref="DiskChange.Unchanged"/>. A touch that keeps the content is Unchanged, and the base takes the new stat (see <see cref="ConfirmTouch"/>).
    /// </summary>
    /// <remarks>
    /// The content is hashed only for a stat that differs with the same length, for a file of at most <see cref="DocumentOptions.ContentCheckLimit"/>
    /// bytes whose base hash is known. A file that is missing while the stat of the base is missing too (a new document before its first save, or a
    /// deleted file the user kept with <see cref="AcceptDiskState"/>) is <see cref="DiskChange.Unchanged"/>.
    /// </remarks>
    /// <exception cref="IOException">The file's stat cannot be read (it is a folder now, say). A file that cannot be read for hashing is Changed.</exception>
    public DiskChange CheckDisk()
    {
        ThrowIfDisposed();
        FileStat now = ReadStat(Path);
        if (now.Length < 0) return _stat.Length < 0 ? DiskChange.Unchanged : DiskChange.Deleted;
        if (now == _stat) return DiskChange.Unchanged;
        return ConfirmTouch(now) ? DiskChange.Unchanged : DiskChange.Changed;
    }

    /// <summary>
    /// Whether the file, whose stat <paramref name="now"/> differs from the base's, still has the base's content: the same length, a base hash known for
    /// the base's stat, and the same hash for the file read now. Then the base takes <paramref name="now"/> and its hash, so that the next check
    /// compares the stat alone. The stat is read again after the hash, so a change made meanwhile is not taken for a touch.
    /// </summary>
    /// <exception cref="IOException">The file's stat cannot be read.</exception>
    private bool ConfirmTouch(FileStat now)
    {
        if (now.Length != _stat.Length || !IsWithinContentLimit(now.Length)) return false;
        if (_contentHash is not { } known || known.Stat != _stat) return false;

        byte[]? hash = HashFile(Path);
        if (hash is null || !hash.AsSpan().SequenceEqual(known.Sha256)) return false;
        if (ReadStat(Path) != now) return false;

        if (_fileBaseStat == _stat) _fileBaseStat = now;
        _stat = now;
        _contentHash = (now, hash);
        return true;
    }

    /// <summary>Whether the content hash of the base is known for its current stat (tests wait for the one taken at open).</summary>
    internal bool HasContentHash => _contentHash is { } known && known.Stat == _stat;

    /// <summary>Whether a file of this length is small enough to be hashed to confirm a touch (see <see cref="DocumentOptions.ContentCheckLimit"/>).</summary>
    private bool IsWithinContentLimit(long length) => length >= 0 && length <= _options.ContentCheckLimit;

    /// <summary>
    /// Takes the content hash of the base in the background, for a file within <see cref="DocumentOptions.ContentCheckLimit"/>. The hash is posted to the
    /// UI thread, which keeps it only while the base still has the stat it was taken with and the document is open. Cancelled by Dispose.
    /// </summary>
    private void StartContentHash()
    {
        if (!IsWithinContentLimit(_stat.Length)) return;

        string path = Path;
        _ = Task.Run(() => HashBase(path), _lifetime.Token);
    }

    /// <summary>
    /// The background hash of the base: the stat, the content, then the stat again. Only when the two stats are equal is the hash posted, and the
    /// UI thread keeps it only while the base's stat is still that one. A read failure posts nothing, so the stat alone decides.
    /// </summary>
    private void HashBase(string path)
    {
        try
        {
            FileStat first = ReadStat(path);
            byte[]? hash = HashFile(path);
            if (hash is null || ReadStat(path) != first) return;

            _post(() =>
            {
                if (!_disposed && _stat == first) _contentHash = (first, hash);
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The stat alone decides for this file.
        }
    }

    /// <summary>
    /// The SHA-256 of the file's content, read without excluding other writers as the save reads it, or null when the file cannot be read.
    /// </summary>
    private static byte[]? HashFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return SHA256.HashData(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Takes the file's state on disk as the one the base is compared with: after this, <see cref="CheckDisk"/> reports the file as it is now, and
    /// a save does not ask about the change again. A file that is missing makes the stat <see cref="FileStat.Missing"/>, so the next save writes
    /// the file again. The base is not read again: a document still reading the file itself (a clean one) cannot keep its rows once the file is gone,
    /// so a caller keeps such a document only with its own choice. The content hash of the base is for the old stat, so until the next save the stat
    /// alone decides.
    /// </summary>
    /// <exception cref="InvalidOperationException">A save is running, or the document is disposed.</exception>
    /// <exception cref="IOException">The file's stat cannot be read.</exception>
    public void AcceptDiskState()
    {
        ThrowIfUnusable();
        _stat = ReadStat(Path);
    }

    /// <summary>
    /// Closes the document: stops the index scan and any save or generation write, closes the page caches and the sources (their temp files
    /// are deleted with them), and deletes the temp folder.
    /// </summary>
    public void Dispose()
    {
        lock (_tempLock)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _lifetime.Cancel();
        _current.Dispose();
        DropPast();
        DropFuture();
        lock (_tempLock)
        {
            _tempFolder?.Dispose();
            _tempFolder = null;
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
            cache = new PageCache(snapshot, Layout.Format, _current.Index, _options.PageBudgetChars);
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }

        // The offsets of the index are the same in the copy: it holds the same bytes.
        _current.SwitchBase(snapshot, cache);
        _baseVersion++;
    }

    private byte[] CopyToMemoryBytes()
    {
        var bytes = new byte[_stat.Length];
        using Stream stream = _current.Source.OpenRead();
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
        string target = Folder().NewFilePath("snapshot");
        var temp = new TempFileSource(target);
        try
        {
            using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (Stream stream = _current.Source.OpenRead())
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

    /// <summary>The per-document temp folder, created on first use under <see cref="DocumentOptions.TempRoot"/>.</summary>
    private TempFolder Folder()
    {
        lock (_tempLock)
        {
            ThrowIfDisposed();
            return _tempFolder ??= TempFolder.Create(_options.TempRoot);
        }
    }

    /// <summary>Opens a private formula spill file in the document's temp folder from a background job.</summary>
    internal FileStream CreateFormulaTempFile()
    {
        lock (_tempLock)
        {
            return new FileStream(Folder().NewFilePath("formula-", ".bin"), FileMode.CreateNew, FileAccess.ReadWrite,
                FileShare.Delete, 4096, FileOptions.DeleteOnClose);
        }
    }

    /// <summary>Captures the expected stat while a formula snapshot still reads the original file.</summary>
    internal FileStat? CaptureFormulaBaseStat() => _current.Source is FileSource ? _fileBaseStat : null;

    /// <summary>Verifies the original file stat before publishing values from a formula snapshot.</summary>
    internal void CheckFormulaBaseStat(FileStat? expected)
    {
        if (expected is { } stat && ReadStat(Path) != stat) throw new FileChangedException(Path);
    }

    /// <summary>Reserves or releases spill bytes from the document's disk budget.</summary>
    internal void ChangeFormulaTempBytes(long bytes)
    {
        lock (_tempLock)
        {
            if (bytes > _diskBudget - _formulaTempBytes) throw new IOException("Formula values exceed the document's disk budget.");
            Interlocked.Add(ref _formulaTempBytes, bytes);
        }
    }

    private void ThrowIfUnusable()
    {
        ThrowIfDisposed();
        if (_busy) throw new InvalidOperationException("A save is running.");
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// Makes room for memory: while the overlays of the current generation, the past ones and the future ones (those not collapsed) together
    /// exceed twice the overlay budget, the oldest past overlay is collapsed (its undo step count kept for the note). When no past overlay is
    /// left, the furthest future generation is dropped with its file, and <see cref="LastNote"/> says so unless a note is already set.
    /// </summary>
    private void EnforceMemory()
    {
        long limit = 2 * _options.OverlayBudgetBytes;
        long total = Overlay.EstimatedBytes;
        foreach (Generation past in _past)
        {
            total += past.Overlay?.EstimatedBytes ?? 0;
        }

        foreach (Generation future in _future)
        {
            total += future.Overlay?.EstimatedBytes ?? 0;
        }

        while (total > limit)
        {
            Generation? oldestPast = _past.FirstOrDefault(past => past.Overlay is not null);
            if (oldestPast is not null)
            {
                total -= oldestPast.Overlay!.EstimatedBytes;
                oldestPast.Collapse();
                continue;
            }

            if (_future.Count == 0) break;
            Generation furthest = _future[0];
            total -= furthest.Overlay?.EstimatedBytes ?? 0;
            _future.RemoveAt(0);
            furthest.Dispose();
            LastNote ??= FutureNote;
        }
    }

    /// <summary>
    /// Keeps the disk for undo: while the temp files of past generations and the formula spills exceed the disk budget, the oldest
    /// past generation is dropped entirely (its file is deleted) and <see cref="LastNote"/> says so.
    /// </summary>
    internal void EnforceDisk()
    {
        long total = _past.Sum(past => past.TempBytes);
        bool dropped = false;
        while (total > _diskBudget - Interlocked.Read(ref _formulaTempBytes) && _past.Count > 0)
        {
            Generation oldest = _past[0];
            _past.RemoveAt(0);
            total -= oldest.TempBytes;
            oldest.Dispose();
            dropped = true;
        }

        if (dropped) LastNote = DiskNote;
    }

    private void DropPast()
    {
        foreach (Generation generation in _past)
        {
            generation.Dispose();
        }

        _past.Clear();
    }

    private void DropFuture()
    {
        foreach (Generation generation in _future)
        {
            generation.Dispose();
        }

        _future.Clear();
    }

    private static string UndoNote(int steps) =>
        $"Undo went back over {(steps == 1 ? "1 edit" : steps + " edits")} at once.";

    /// <summary>
    /// The stat of a file; the folder and read failures of <see cref="FileStat.Read"/> become IOExceptions. A missing file is
    /// <see cref="FileStat.Missing"/>, whatever the stat reports for it.
    /// </summary>
    private static FileStat ReadStat(string path)
    {
        try
        {
            FileStat stat = FileStat.Read(path);
            return stat.Length < 0 ? FileStat.Missing : stat;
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

    /// <summary>
    /// A generation over a base with its index scan started in the background (the file's own index, or a copy's).
    /// </summary>
    private static Generation StartGeneration(IByteSource source, CsvLayout layout, DataStart start, Action<Action> post, DocumentOptions options, FormulaSet initialFormulas, bool isFileBase)
    {
        var index = new RecordIndex(start);
        var scan = new CancellationTokenSource();
        Generation generation;
        try
        {
            generation = new Generation(source, start, layout.SkipLines, index, scan, isFileBase, layout.Format, options, initialFormulas);
        }
        catch
        {
            scan.Dispose();
            throw;
        }

        _ = RecordIndex.BuildAsync(source, layout.Format, start, index, post, scan.Token);
        return generation;
    }

    /// <summary>The free space of the temp root's drive, less 1 GB, at most 4 GB and at least 0; 0 when the drive cannot be read.</summary>
    private static long DefaultDiskBudget(string tempRoot)
    {
        const long gigabyte = 1024L * 1024 * 1024;
        try
        {
            string root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(tempRoot)) ?? throw new IOException("No drive.");
            long free = new DriveInfo(root).AvailableFreeSpace - gigabyte;
            return Math.Max(0, Math.Min(4 * gigabyte, free));
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The drive is unknown: no undo history is kept on disk.
            return 0;
        }
    }

    private static void CheckOptions(DocumentOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(options.TempRoot);
        ArgumentOutOfRangeException.ThrowIfNegative(options.MemorySnapshotLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(options.FormulaWorkLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(options.FormulaResultBudgetBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(options.PageBudgetChars);
        ArgumentOutOfRangeException.ThrowIfNegative(options.ContentCheckLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(options.OverlayBudgetBytes);
        if (options.DiskBudgetBytes is { } disk) ArgumentOutOfRangeException.ThrowIfNegative(disk);
    }

    /// <summary>
    /// One generation of the document: a base (a source, its index and the page cache over it) and the overlay of edits over it, with its undo
    /// log. Older generations keep the base and the index; their page cache is closed; their overlay may be collapsed (dropped) to save memory.
    /// </summary>
    private sealed class Generation : IDisposable
    {
        private readonly CsvFormat _format;
        private readonly DocumentOptions _options;

        public Generation(IByteSource source, DataStart start, int skipLines, RecordIndex index, CancellationTokenSource scan, bool isFileBase, CsvFormat format, DocumentOptions options, FormulaSet initialFormulas, bool isTransformed = false)
        {
            Source = source;
            Start = start;
            SkipLines = skipLines;
            Index = index;
            Scan = scan;
            IsFileBase = isFileBase;
            IsTransformed = isTransformed;
            InitialFormulas = initialFormulas;
            _format = format;
            _options = options;
            Cache = new PageCache(source, format, index, options.PageBudgetChars);
            Overlay = new Overlay(new IndexRows(this), options.OverlayBudgetBytes, InitialFormulas);
        }

        public IByteSource Source { get; private set; }

        public DataStart Start { get; }

        /// <summary>The number of physical lines skipped before the data in this generation's base.</summary>
        public int SkipLines { get; }

        public RecordIndex Index { get; }

        /// <summary>The cancellation of the index scan (cancelled when the generation is disposed).</summary>
        public CancellationTokenSource Scan { get; }

        /// <summary>True when this generation's base and edits are the file as it was read or last saved.</summary>
        public bool IsFileBase { get; }

        /// <summary>
        /// True for a generation made by a bulk operation (its boundary is a step of undo and redo). False for the first generation and for a
        /// consolidated one, whose start is the end of the previous generation: that boundary is invisible.
        /// </summary>
        public bool IsTransformed { get; }

        /// <summary>For a transformed generation, where the cursor was on the other side of the step into it, as a step of an overlay keeps it.</summary>
        public CellPlace? Place { get; set; }

        /// <summary>The page cache; null while the generation is not current.</summary>
        public PageCache? Cache { get; private set; }

        /// <summary>True when a read of the file (the base is a <see cref="FileSource"/>) failed; see <see cref="CsvDocument.ReadFailed"/>.</summary>
        public bool ReadFailed { get; set; }

        /// <summary>The overlay; null when the generation is older and its edits were collapsed.</summary>
        public Overlay? Overlay { get; private set; }

        /// <summary>The starting set of formula definitions, retained even when the overlay is collapsed.</summary>
        public FormulaSet InitialFormulas { get; }

        /// <summary>The undo steps the overlay had when it was collapsed.</summary>
        public int CollapsedSteps { get; private set; }

        /// <summary>True when dropping the overlay discarded structural changes.</summary>
        public bool CollapsedStructuralSteps { get; private set; }

        /// <summary>Forgets discarded positions when a new generation branches from the active overlay.</summary>
        public void ForgetCollapsedStructure() => CollapsedStructuralSteps = false;

        public bool IsCollapsed => Overlay is null;

        /// <summary>The size of the base when it is a temp file (the disk budget counts it), else 0.</summary>
        public long TempBytes => Source is TempFileSource ? Source.Length : 0;

        /// <summary>Opens the page cache again, and an empty overlay when the edits were collapsed.</summary>
        public void Activate()
        {
            Cache ??= new PageCache(Source, _format, Index, _options.PageBudgetChars);
            Overlay ??= new Overlay(new IndexRows(this), _options.OverlayBudgetBytes, InitialFormulas);
        }

        /// <summary>Closes the page cache: the generation is not read until it is activated again.</summary>
        public void Deactivate()
        {
            Cache?.Dispose();
            Cache = null;
        }

        /// <summary>Drops the overlay (its edits are no longer in memory), keeping the number of undo steps it had.</summary>
        public void Collapse()
        {
            CollapsedSteps = Overlay!.UndoSteps;
            CollapsedStructuralSteps = Overlay.HasStructuralSteps;
            Overlay = null;
        }

        /// <summary>Switches the rows to another source with its own cache; the old cache is closed. The index's offsets stay valid.</summary>
        public void SwitchBase(IByteSource source, PageCache cache)
        {
            PageCache? old = Cache;
            Source = source;
            Cache = cache;
            ReadFailed = false;
            old?.Dispose();
        }

        /// <summary>Stops the scan and closes the cache and the source (which deletes a temp file).</summary>
        public void Dispose()
        {
            Scan.Cancel();
            Scan.Dispose();
            Cache?.Dispose();
            Cache = null;
            Source.Dispose();
        }
    }

    /// <summary>The base rows of the overlay: the index's count and fields, read through the generation's current cache.</summary>
    /// <remarks>
    /// A base that is the file itself (<see cref="FileSource"/>) can fail to read a page when the file changed on disk after it was indexed. The
    /// overlay is read on the UI thread, where nothing catches it, so that row is given as a malformed record with <see cref="ChangedReason"/>: it
    /// is not cached, and <see cref="CsvDocument.ReadFailed"/> is set. Any other source (a snapshot in memory or in a temp file) keeps throwing: its
    /// failure is a real error.
    /// </remarks>
    private sealed class IndexRows(Generation owner) : IBaseRows
    {
        /// <summary>The reason of the malformed record a read of a changed file gives.</summary>
        internal const string ChangedReason = "The file changed on disk; reloading.";

        public int RowCount => owner.Index.RowCount;

        public CsvRecord Record(int row)
        {
            try
            {
                return owner.Cache!.Record(row);
            }
            catch (IOException) when (owner.Source is FileSource)
            {
                owner.ReadFailed = true;
                return new CsvRecord(0, 0, 0, [string.Empty], ChangedReason);
            }
        }

        public CsvRecord? Header => owner.Start.Header;

        public int MaxFieldCount => owner.Index.MaxFieldCount;
    }
}
