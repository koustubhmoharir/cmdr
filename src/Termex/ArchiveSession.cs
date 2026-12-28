using System.Text.Json;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>
/// The archive editor: an archive file opens in a tab that lists its entries. It is chosen by the file's name, without regard to case, and it never
/// opens a file that is not named as an archive (such a file is opened with Open with). Opening it creates nothing and reads the whole archive
/// nowhere: the tab shows at once and the archive is read on a worker thread (see <see cref="ArchiveSession"/>).
/// </summary>
public sealed class ArchiveEditorFactory : IEditorFactory
{
    // The archives the tab opens. A plain .gz or .xz is a compressed file, not an archive, so only the compressed tars are named here.
    private static readonly string[] Extensions =
    [
        ".zip", ".7z", ".rar", ".tar", ".tgz", ".tar.gz", ".tar.xz", ".txz", ".tar.bz2", ".tbz", ".tbz2", ".tar.zst", ".tzst",
    ];

    private readonly TextDisplayOptions _display;

    /// <summary>
    /// The first read of a tab, on a worker thread. A test replaces it to hold the read back; it is here because the read starts with the tab.
    /// </summary>
    internal Func<string, CancellationToken, Action<long, long>, ArchiveDocument> ReadDocument { get; set; } =
        (path, cancellation, progress) => ArchiveDocument.Open(path, cancellation, progress);

    /// <summary>Creates the factory. The text of an entry shows the line numbers the text editor shows, so the choice is shared with it.</summary>
    /// <param name="display">The choices of the text editor's run.</param>
    internal ArchiveEditorFactory(TextDisplayOptions display)
    {
        ArgumentNullException.ThrowIfNull(display);
        _display = display;
    }

    /// <inheritdoc/>
    public string Id => "archive";

    /// <inheritdoc/>
    public string Name => "Archive";

    /// <inheritdoc/>
    public bool Matches(string path) => Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>Opens the archive's tab. The file is read later, on a worker thread, so this returns at once and never creates the file.</summary>
    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation) => new ArchiveSession(host, path, _display, ReadDocument);
}

/// <summary>
/// The tab of an archive file: its entries in an <see cref="ArchiveView"/>, with copies out of it and changes that wait for a save. The archive is read by
/// <see cref="ArchiveDocument.Open"/> on a worker thread, and the tab shows <c>Reading foo.tar.gz…</c> until it is read. A failure stays in the tab,
/// with F5 to try again.
/// </summary>
/// <remarks>
/// The document is used on the UI thread. A read, a save, the walk of files to add and the read of an entry's text block, so each runs on a worker
/// thread, and its result is applied on the UI thread when it is still wanted. A later read refreshes the document, so that the pending changes are
/// kept. What runs is named in one place (<see cref="Shown"/>), which Esc follows. Workers only write numbers to fields, which a timer reads, so
/// that a fast reader does not fill the UI thread with posts.
/// </remarks>
internal sealed class ArchiveSession : IEditorSession, IEditorViewState
{
    /// <summary>The answer to a change, a refresh or a save while a save runs.</summary>
    internal const string BeingSaved = "The archive is being saved.";

    private const string StillReading = "The archive is still being read.";

    // How often the status follows the progress of a save or a read.
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly IEditorHost _host;
    private readonly string _path;
    private readonly ArchiveView _view;
    private readonly Func<string, CancellationToken, Action<long, long>, ArchiveDocument> _readDocument;
    private readonly List<Opening> _openings = [];
    private ArchiveDocument? _document;
    private Reading? _reading;
    private int _readSeq;
    private Saving? _saving;
    private object? _ticker;
    private CancellationTokenSource? _adding;
    private int _addSeq;
    private long _revision;
    private bool _disposed;
    private string? _restoreState;

    /// <summary>Creates the tab and starts reading the archive. The tab shows the reading at once.</summary>
    /// <param name="host">The host of the editor, whose application the view runs in and which opens the entries' text.</param>
    /// <param name="path">The archive's file.</param>
    /// <param name="display">The text editor's line numbers, which the entries' text tabs share.</param>
    /// <param name="readDocument">The first read, or null for <see cref="ArchiveDocument.Open(string, CancellationToken, Action{long, long})"/>.</param>
    internal ArchiveSession(
        IEditorHost host,
        string path,
        TextDisplayOptions display,
        Func<string, CancellationToken, Action<long, long>, ArchiveDocument>? readDocument = null)
    {
        _host = host;
        _path = path;
        _readDocument = readDocument ?? ((file, cancellation, progress) => ArchiveDocument.Open(file, cancellation, progress));
        _view = new ArchiveView(host.App, path, display);
        _view.Changed += () => Changed?.Invoke();
        _view.TextRequested += entry => TextRequested?.Invoke(entry);
        _view.Notice += message => Notice?.Invoke(message);
        _view.ReadAgain += Reread;
        _view.Edited += Edited;
        _view.SaveRequested += () => SaveRequested?.Invoke();
        _view.IsSaving = () => _saving is not null;
        _view.CancelActivity = CancelActivity;
        Open();
    }

    /// <summary>Raised when an entry's text is asked for (Enter on a file). The workspace opens it read-only, with the path of the entry in the archive.</summary>
    internal event Action<string>? TextRequested;

    /// <summary>Raised with a message for the user, such as why a link cannot be opened.</summary>
    internal event Action<string>? Notice;

    /// <summary>Raised when a save is chosen in the tab's menus. The workspace saves, as it does for the save key.</summary>
    internal event Action? SaveRequested;

    /// <summary>
    /// Starts a job of this tab: a copy out or the extract of the whole archive. The workspace sets it, and it starts the job owned by this tab. False
    /// when the job does not start.
    /// </summary>
    internal Func<FileJobRequest, bool>? StartJob
    {
        get => _view.StartJob;
        set => _view.StartJob = value;
    }

    /// <summary>The folder of the split browser's other side, or null when no browser is open above the archive.</summary>
    internal Func<string?> OtherFolder
    {
        get => _view.OtherFolder;
        set => _view.OtherFolder = value;
    }

    /// <summary>Raised with the column formats the user chose, so that the workspace keeps them.</summary>
    internal event Action<FileListFormats>? FormatsChosen
    {
        add => _view.FormatsChosen += value;
        remove => _view.FormatsChosen -= value;
    }

    /// <summary>Runs the blocking part of a save, on a worker thread. A test replaces it to hold a save back.</summary>
    internal Func<ArchiveSave, Action<ArchiveSaveProgress>, CancellationToken, ArchiveSaveResult> RunSave { get; set; } =
        (save, progress, cancellation) => save.Run(progress, cancellation);

    /// <summary>Reads the file again, on a worker thread. A test replaces it to hold the read back.</summary>
    internal Func<ArchiveRefresh, CancellationToken, Action<long, long>, ArchiveRefreshResult> RunRefresh { get; set; } =
        (refresh, cancellation, progress) => refresh.Run(cancellation, progress);

    /// <summary>Reads the text of an entry, on a worker thread. The workspace calls it, and a test replaces it to hold the read back.</summary>
    internal Func<ArchiveListing, string, long?, CancellationToken, SourceText> ReadText { get; set; } = ReadOnlyTextSession.ReadEntry;

    /// <summary>How long a read again or the opening of a text runs before the status names it, so that a quick one does not flicker.</summary>
    internal TimeSpan ShowDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Walks the files to add, on a worker thread. A test replaces it to hold the walk back.</summary>
    internal Func<IReadOnlyList<string>, CancellationToken, ArchiveAddition> ReadAddition { get; set; } = ArchiveAddition.Read;

    /// <summary>The document of the archive, once it is read, or null while it is read or after a failure. The workspace copies from it.</summary>
    internal ArchiveDocument? Document => _document;

    /// <summary>The view of the tab, which the workspace shows the job's questions and problems in.</summary>
    internal ArchiveView ArchiveView => _view;

    /// <inheritdoc/>
    public View View => _view;

    /// <inheritdoc/>
    public string Path => _path;

    /// <inheritdoc/>
    public bool IsDirty => _document?.IsDirty == true;

    /// <inheritdoc/>
    public bool IsBusy => _saving is not null;

    /// <inheritdoc/>
    public long Revision => _revision;

    /// <inheritdoc/>
    public string? LossWarning => null;

    /// <inheritdoc/>
    public event Action? Changed;

    /// <inheritdoc/>
    public bool PrepareToLeave() => true;

    /// <summary>Activating the tab reads the archive again when its file changed on disk, keeping the folder, the cursor and the pending changes.</summary>
    public void Activate()
    {
        if (_document is { } document && _reading is null && _saving is null && document.ChangedOnDisk()) Refresh();
    }

    /// <inheritdoc/>
    public void Deactivate()
    {
    }

    /// <summary>
    /// Writes the pending changes into the archive on a worker thread. The status shows the progress, and Esc in the tab cancels it. A save that
    /// finds the file changed on disk reads it again, keeps the changes and saves nothing.
    /// </summary>
    public void Save(Action<bool> completed)
    {
        if (_disposed)
        {
            completed(false);
            return;
        }

        if (_saving is not null)
        {
            Notice?.Invoke(BeingSaved);
            completed(false);
            return;
        }

        if (_document is not { IsDirty: true } document)
        {
            completed(true);
            return;
        }

        // A save over a version that is about to be replaced could not be adopted.
        if (_reading is not null)
        {
            Notice?.Invoke(StillReading);
            completed(false);
            return;
        }

        if (document.ReadOnlyReason is { } reason)
        {
            completed(false);
            ShowError("Save", reason);
            return;
        }

        ArchiveSave save = document.BeginSave();
        var saving = new Saving(new CancellationTokenSource(), completed);
        _saving = saving;
        ShowActivity();
        Changed?.Invoke();

        Func<ArchiveSave, Action<ArchiveSaveProgress>, CancellationToken, ArchiveSaveResult> run = RunSave;
        CancellationToken token = saving.Cancellation.Token;
        Task.Run(() =>
        {
            using (save)
            {
                return run(save, saving.Report, token);
            }
        }).ContinueWith(
            finished => _host.App.Invoke(() => Saved(saving, finished)),
            TaskScheduler.Default);
    }

    /// <summary>
    /// Adds files and folders of the disk to the folder shown now, as a change that waits for the save. The walk of the disk runs on a worker thread.
    /// Returns false, after telling the user why, when nothing is started.
    /// </summary>
    /// <param name="diskPaths">The files and folders to add, each under its own name.</param>
    /// <param name="dialogClosed">Runs after the dialog that lists the refused items, so that the focus can go back.</param>
    internal bool AddFromDisk(IReadOnlyList<string> diskPaths, Action dialogClosed)
    {
        if (_disposed) return false;
        string? refusal = _document is not { } document ? StillReading
            : _saving is not null ? BeingSaved
            : document.ReadOnlyReason ?? (_adding is not null ? "Files are still being read." : null);
        if (refusal is not null)
        {
            Notice?.Invoke(refusal);
            return false;
        }

        string folder = _view.FolderShown;
        var cancellation = new CancellationTokenSource();
        _adding = cancellation;
        int seq = ++_addSeq;
        ShowActivity();

        Func<IReadOnlyList<string>, CancellationToken, ArchiveAddition> read = ReadAddition;
        CancellationToken token = cancellation.Token;
        Task.Run(() => read(diskPaths, token)).ContinueWith(
            finished => _host.App.Invoke(() => Read(seq, folder, diskPaths, finished, dialogClosed)),
            TaskScheduler.Default);
        return true;
    }

    /// <summary>Whether the text of this entry is being read, so that a second request waits for that read.</summary>
    /// <param name="entry">The entry's path in the archive.</param>
    internal bool IsOpening(string entry) => _openings.Any(opening => opening.Entry == entry);

    /// <summary>
    /// Records that the text of an entry is read, so that the status names it and Esc, a close of the tab or the workspace's end can cancel it.
    /// </summary>
    /// <param name="entry">The entry's path in the archive.</param>
    /// <returns>The opening, whose token the read takes and which is given back with <see cref="EndOpening"/>.</returns>
    internal Opening BeginOpening(string entry)
    {
        var opening = new Opening(entry);
        _openings.Add(opening);
        ShowLater(opening);
        return opening;
    }

    /// <summary>Ends an opening. False when it was cancelled, so that its result is not wanted.</summary>
    internal bool EndOpening(Opening opening)
    {
        if (!_openings.Remove(opening)) return false;
        Stop(opening);
        ShowActivity();
        return true;
    }

    /// <summary>Captures the folder and the cursor, so that the tab opens at them again after a restart.</summary>
    public string CaptureViewState() => JsonSerializer.Serialize(_view.CaptureState());

    /// <summary>Keeps the folder and the cursor for when the archive is read. An invalid state is ignored.</summary>
    public void RestoreViewState(string state)
    {
        _restoreState = state;
        try
        {
            if (JsonSerializer.Deserialize<ArchiveViewState>(state) is { Version: 1 } saved) _view.Restore(saved);
        }
        catch (JsonException)
        {
            _restoreState = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _readSeq++;
        EndRead();
        foreach (Opening opening in _openings) Stop(opening);
        _openings.Clear();
        if (_ticker is { } ticker) _host.App.RemoveTimeout(ticker);
        _ticker = null;
        _addSeq++;
        _adding?.Cancel();
        _adding?.Dispose();
        _adding = null;

        // The save ends by itself, and tells its caller then. The snapshot keeps the archive open until it has.
        _saving?.Cancellation.Cancel();

        // The view goes first, so that no read of its preview or its list reaches the document after it is closed.
        _view.Dispose();
        _document?.Dispose();
        _document = null;
    }

    // F5: a document that is there is refreshed, and after a failed first read the archive is opened again.
    private void Reread()
    {
        if (_disposed) return;
        if (_document is null) Open();
        else Refresh();
    }

    // Reads the archive on a worker thread, and shows it on the UI thread when it is read. A read that is superseded or ends after the tab is disposed
    // gives its document back.
    private void Open()
    {
        if (_disposed) return;
        Reading reading = NewRead(first: true);
        CancellationToken token = reading.Token;
        int seq = _readSeq;
        ShowActivity();
        Func<string, CancellationToken, Action<long, long>, ArchiveDocument> read = _readDocument;
        Task.Run(() => read(_path, token, reading.Progress.Report), token).ContinueWith(
            finished => _host.App.Invoke(() => Opened(seq, finished)),
            TaskScheduler.Default);
    }

    // Reads the file again for the document that is shown, which keeps its pending changes.
    private void Refresh()
    {
        if (_disposed || _document is not { } document) return;
        Reading reading = NewRead(first: false);
        CancellationToken token = reading.Token;
        int seq = _readSeq;
        bool changed = document.ChangedOnDisk();
        ArchiveRefresh refresh = document.BeginRefresh();
        Func<ArchiveRefresh, CancellationToken, Action<long, long>, ArchiveRefreshResult> run = RunRefresh;
        Task.Run(() => run(refresh, token, reading.Progress.Report), token).ContinueWith(
            finished => _host.App.Invoke(() => Refreshed(seq, changed, finished)),
            TaskScheduler.Default);
    }

    // Supersedes the read that runs, if any, and starts the next one. A read again is named only after a moment; a first read at once.
    private Reading NewRead(bool first)
    {
        EndRead();
        var reading = new Reading(first);
        _reading = reading;
        _readSeq++;
        if (!first) ShowLater(reading);
        return reading;
    }

    // Ends the read that runs, if any. Its token is cancelled, which does nothing to one that has ended.
    private void EndRead()
    {
        if (_reading is not { } reading) return;
        _reading = null;
        Stop(reading);
    }

    // Names the pending work in the status once it has run for a moment.
    private void ShowLater(Pending pending) => pending.Timer = _host.App.AddTimeout(ShowDelay, () =>
    {
        pending.Timer = null;
        pending.IsShown = true;
        ShowActivity();
        return false;
    });

    // Cancels pending work and removes its timer.
    private void Stop(Pending pending)
    {
        if (pending.Timer is { } timer) _host.App.RemoveTimeout(timer);
        pending.Timer = null;
        pending.Cancellation.Cancel();
        pending.Cancellation.Dispose();
    }

    private void Opened(int seq, Task<ArchiveDocument> finished)
    {
        if (seq != _readSeq || _disposed)
        {
            if (finished.Status == TaskStatus.RanToCompletion) finished.Result.Dispose();
            return;
        }

        EndRead();
        ShowActivity();
        if (finished.Status == TaskStatus.RanToCompletion)
        {
            _document = finished.Result;
            _view.ShowDocument(finished.Result, _restoreState);
            _restoreState = null;
            Changed?.Invoke();
            return;
        }

        ShowReadFailure(finished);
    }

    private void Refreshed(int seq, bool changedOnDisk, Task<ArchiveRefreshResult> finished)
    {
        if (seq != _readSeq || _disposed || _document is not { } document)
        {
            if (finished.Status == TaskStatus.RanToCompletion) finished.Result.Dispose();
            return;
        }

        EndRead();
        ShowActivity();
        if (finished.Status != TaskStatus.RanToCompletion)
        {
            ShowReadFailure(finished);
            return;
        }

        using ArchiveRefreshResult result = finished.Result;
        bool pending = document.IsDirty;
        if (!document.Adopt(result))
        {
            // A change was made while the file was read, so the result does not fit any more.
            Refresh();
            return;
        }

        _revision++;
        _view.ShowListing();
        if (changedOnDisk && pending)
        {
            Notice?.Invoke($"{System.IO.Path.GetFileName(_path)} changed on disk. Your changes were kept: check them and save again.");
        }

        Changed?.Invoke();
        FileJobError[] lost = result.LostAdditions
            .Select(entry => new FileJobError(entry, $"'{entry}' is not added any more, since the archive now has something else there."))
            .ToArray();
        ProblemsDialog.Show(_host.App, _view, "Changes dropped", lost, () => { });
    }

    // A failed read keeps what the tab showed, and says why.
    private void ShowReadFailure(Task finished)
    {
        if (finished.Status == TaskStatus.Canceled) return;
        Exception? error = finished.Exception?.GetBaseException();
        _view.ShowFailure(error is ArchiveException or IOException ? error.Message : "The archive cannot be read.");
        Changed?.Invoke();
    }

    // The save has ended. The tab stays busy until the view shows the outcome, so that a close that waits for the save does not go on before that.
    private void Saved(Saving saving, Task<ArchiveSaveResult> finished)
    {
        saving.Cancellation.Dispose();
        ArchiveSaveResult? result = finished.Status == TaskStatus.RanToCompletion ? finished.Result : null;
        if (_disposed || _document is not { } document)
        {
            result?.Dispose();
            saving.Completed(false);
            return;
        }

        Exception? error = finished.Exception?.GetBaseException();
        bool saved = false;
        if (result is not null)
        {
            using (result)
            {
                saved = document.Adopt(result);
            }
        }

        if (saved) _view.ShowListing();
        _saving = null;
        ShowActivity();

        // The caller is told before an error is shown, so that a close that asked for the save gives the tab back first.
        if (saved)
        {
            Notice?.Invoke($"Saved {System.IO.Path.GetFileName(_path)}");
            saving.Completed(true);
        }
        else if (error is OperationCanceledException || finished.IsCanceled)
        {
            Notice?.Invoke("Save cancelled. Nothing was changed.");
            saving.Completed(false);
        }
        else if (error is ArchiveChangedException)
        {
            Refresh();
            saving.Completed(false);
        }
        else
        {
            saving.Completed(false);
            ShowError("Save", error is ArchiveException or IOException or UnauthorizedAccessException ? error.Message : "The archive cannot be saved.");
        }

        Changed?.Invoke();
    }

    // The files to add are read. They are added when the tab still takes them, to the folder that was shown when they were asked for.
    private void Read(int seq, string folder, IReadOnlyList<string> diskPaths, Task<ArchiveAddition> finished, Action dialogClosed)
    {
        if (seq != _addSeq || _disposed || _document is not { } document) return;
        _adding?.Dispose();
        _adding = null;
        ShowActivity();
        if (finished.Status != TaskStatus.RanToCompletion)
        {
            Exception? error = finished.Exception?.GetBaseException();
            if (error is not null and not OperationCanceledException)
            {
                ShowError("Add to archive", error is IOException or UnauthorizedAccessException ? error.Message : "The files cannot be read.", dialogClosed);
            }

            return;
        }

        if (_saving is not null)
        {
            Notice?.Invoke($"{BeingSaved} Nothing was added.");
            return;
        }

        if (document.ReadOnlyReason is { } reason)
        {
            Notice?.Invoke(reason);
            return;
        }

        if (document.Listing.Find(folder) is not { Kind: ArchiveNodeKind.Folder })
        {
            Notice?.Invoke($"{folder} is no longer a folder of the archive. Nothing was added.");
            return;
        }

        ArchiveListing before = document.Listing;
        ArchiveAddResult result = document.Add(folder, finished.Result);
        _view.ShowAdded(folder, FirstAdded(folder, diskPaths, result));
        if (!ReferenceEquals(before, document.Listing)) Edited();
        if (Summary(result) is { } summary) Notice?.Invoke(summary);
        ProblemsDialog.Show(_host.App, _view, "Not added", result.Refused, dialogClosed);
    }

    // The name of the first item given that is in the folder now, or null. A refused one is not, even when the folder had an entry of its name.
    private string? FirstAdded(string folder, IReadOnlyList<string> diskPaths, ArchiveAddResult result)
    {
        var refused = result.Refused.Select(problem => problem.Path).ToHashSet(PathComparison.Comparer);
        return diskPaths
            .Where(path => !refused.Contains(System.IO.Path.GetFullPath(path)))
            .Select(path => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)))
            .FirstOrDefault(name => _document?.Listing.Find(folder.Length == 0 ? name : folder + "/" + name) is { Change: not ArchiveChange.Deleted });
    }

    // What an add did, or null when it did nothing and the refused items say why.
    private static string? Summary(ArchiveAddResult result)
    {
        if (result.Added == 0 && result.Replaced == 0) return result.Refused.Count == 0 ? "Nothing was added." : null;
        var parts = new List<string>();
        if (result.Added > 0) parts.Add($"added {result.Added}");
        if (result.Replaced > 0) parts.Add($"replaced {result.Replaced}");
        string text = string.Join(" and ", parts);
        string noun = result.Added + result.Replaced == 1 ? "item" : "items";
        return $"{char.ToUpperInvariant(text[0])}{text[1..]} {noun}. Save with ^S.";
    }

    // What the status names, and how Esc cancels it, in this order: the save, the read again, the walk of the files to add, and the latest opening
    // of a text. A read again or an opening is only there once it has run for a moment. Null when there is nothing to name.
    private (string Text, Action Cancel)? Shown()
    {
        if (_saving is { } saving) return (saving.Text, saving.Cancellation.Cancel);
        if (_reading is { IsShown: true, IsFirst: false } reading)
        {
            return (reading.Progress.Value is { } percent ? $"Reading {percent}%" : "Reading…", CancelRead);
        }

        if (_adding is not null) return ("Reading files…", CancelAdding);
        if (_openings.LastOrDefault(opening => opening.IsShown) is { } latest)
        {
            return ($"Opening {System.IO.Path.GetFileName(latest.Entry)}…", () => EndOpening(latest));
        }

        return null;
    }

    // Esc in the tab cancels what the status names. False when it names nothing.
    private bool CancelActivity()
    {
        if (Shown() is not { } shown) return false;
        shown.Cancel();
        return true;
    }

    // What is shown stays, and the file is read again on F5 or on the next activation.
    private void CancelRead()
    {
        _readSeq++;
        EndRead();
        ShowActivity();
        Notice?.Invoke("Reading cancelled.");
    }

    private void CancelAdding()
    {
        _addSeq++;
        _adding?.Cancel();
        _adding?.Dispose();
        _adding = null;
        ShowActivity();
        Notice?.Invoke("Adding cancelled. Nothing was added.");
    }

    // Puts what runs into the view: the first read in the list's place, and everything else in the status. It also starts and stops the timer
    // that follows the progress, so that none runs when there is none to follow.
    private void ShowActivity()
    {
        if (_reading is { IsFirst: true } first) _view.ShowReading(System.IO.Path.GetFileName(_path), first.Progress.Value);
        _view.ShowActivity(Shown()?.Text);

        bool follows = _saving is not null || _reading is not null;
        if (follows && _ticker is null)
        {
            _ticker = _host.App.AddTimeout(ProgressInterval, () =>
            {
                ShowActivity();
                return true;
            });
        }
        else if (!follows && _ticker is { } ticker)
        {
            _host.App.RemoveTimeout(ticker);
            _ticker = null;
        }
    }

    // A change of the document, from the tab's keys or an add: the tab's star and a close that asked about the tab follow it.
    private void Edited()
    {
        _revision++;
        Changed?.Invoke();
    }

    private void ShowError(string title, string message, Action? closed = null) => Confirm.Error(_host.App, _view, title, message, closed);

    // How far work is in percent. A worker reports very often, so it only keeps the number, which the UI timer reads.
    private sealed class Percentage
    {
        private volatile int _value = -1;

        // Null while nothing was reported.
        public int? Value => _value is var value && value < 0 ? null : value;

        public void Report(long done, long total)
        {
            if (total > 0) _value = (int)Math.Clamp(done * 100.0 / total, 0, 100);
        }
    }

    // A save that runs: how to cancel it, whom to tell, and how far it is.
    private sealed class Saving(CancellationTokenSource cancellation, Action<bool> completed)
    {
        private readonly Percentage _written = new();
        private volatile bool _checking;

        public CancellationTokenSource Cancellation { get; } = cancellation;

        public Action<bool> Completed { get; } = completed;

        public string Text => _checking ? "Checking…" : $"Saving {_written.Value ?? 0}%";

        // Called by the save on its worker thread.
        public void Report(ArchiveSaveProgress progress)
        {
            if (progress.Checking) _checking = true;
            else _written.Report(progress.Done, progress.Total);
        }
    }

    // Work that Esc cancels and that the status names only after a moment.
    internal abstract class Pending
    {
        private protected Pending()
        {
            Token = Cancellation.Token;
        }

        internal CancellationTokenSource Cancellation { get; } = new();

        // Kept apart, since the source is disposed when the work is cancelled while its worker still reads the token.
        internal CancellationToken Token { get; }

        internal bool IsShown { get; set; }

        // The timer that shows it, until it has run.
        internal object? Timer { get; set; }
    }

    // A read of the archive: the first one, or one again.
    private sealed class Reading(bool first) : Pending
    {
        public bool IsFirst { get; } = first;

        public Percentage Progress { get; } = new();
    }

    /// <summary>The read of the text of an entry, from <see cref="BeginOpening"/>.</summary>
    internal sealed class Opening(string entry) : Pending
    {
        /// <summary>The entry's path in the archive.</summary>
        internal string Entry { get; } = entry;
    }
}

/// <summary>The state of an archive tab that is kept with the workspace: the folder shown, and the entry under the cursor.</summary>
/// <param name="Version">The version of the state.</param>
/// <param name="Folder">The folder's path in the archive, with '/' between its parts. Empty for the root.</param>
/// <param name="Cursor">The name of the entry under the cursor, or null.</param>
internal sealed record ArchiveViewState(int Version, string Folder, string? Cursor);
