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
    public IEditorSession? Open(IEditorHost host, string path, FileCreation creation) => new ArchiveSession(host, path, _display);
}

/// <summary>
/// The tab of an archive file: its entries in an <see cref="ArchiveView"/>, read-only, with copies out of it. The archive is read by
/// <see cref="ArchiveDocument.Open"/> on a worker thread, and the tab shows <c>Reading foo.tar.gz…</c> until it is read. A failure stays in the tab,
/// with F5 to try again. Nothing is saved: the archive is changed only by a later task.
/// </summary>
/// <remarks>
/// The document is used on the UI thread. A document that arrives after the tab is disposed is disposed at once. Activating the tab reads the
/// archive again when its file changed on disk, and the view keeps its folder and cursor.
/// </remarks>
internal sealed class ArchiveSession : IEditorSession, IEditorViewState
{
    private readonly IEditorHost _host;
    private readonly string _path;
    private readonly ArchiveView _view;
    private ArchiveDocument? _document;
    private CancellationTokenSource? _reading;
    private int _readSeq;
    private bool _disposed;
    private string? _restoreState;

    /// <summary>Creates the tab and starts reading the archive. The tab shows the reading at once.</summary>
    /// <param name="host">The host of the editor, whose application the view runs in and which opens the entries' text.</param>
    /// <param name="path">The archive's file.</param>
    /// <param name="display">The text editor's line numbers, which the entries' text tabs share.</param>
    internal ArchiveSession(IEditorHost host, string path, TextDisplayOptions display)
    {
        _host = host;
        _path = path;
        _view = new ArchiveView(host.App, path, display);
        _view.Changed += () => Changed?.Invoke();
        _view.TextRequested += entry => TextRequested?.Invoke(entry);
        _view.Notice += message => Notice?.Invoke(message);
        _view.ReadAgain += () => StartRead(keep: true);
        StartRead(keep: false);
    }

    /// <summary>Raised when an entry's text is asked for (Enter on a file). The workspace opens it read-only, with the path of the entry in the archive.</summary>
    internal event Action<string>? TextRequested;

    /// <summary>Raised with a message for the user, such as why a link cannot be opened.</summary>
    internal event Action<string>? Notice;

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

    /// <summary>The document of the archive, once it is read, or null while it is read or after a failure. The workspace copies from it.</summary>
    internal ArchiveDocument? Document => _document;

    /// <summary>The view of the tab, which the workspace shows the job's questions and problems in.</summary>
    internal ArchiveView ArchiveView => _view;

    /// <inheritdoc/>
    public View View => _view;

    /// <inheritdoc/>
    public string Path => _path;

    /// <inheritdoc/>
    public bool IsDirty => false;

    /// <inheritdoc/>
    public bool IsBusy => false;

    /// <inheritdoc/>
    public long Revision => 0;

    /// <inheritdoc/>
    public string? LossWarning => null;

    /// <inheritdoc/>
    public event Action? Changed;

    /// <inheritdoc/>
    public bool PrepareToLeave() => true;

    /// <summary>Activating the tab reads the archive again when its file changed on disk, keeping the folder and the cursor.</summary>
    public void Activate()
    {
        if (_document is { } document && _reading is null && document.ChangedOnDisk()) StartRead(keep: true);
    }

    /// <inheritdoc/>
    public void Deactivate()
    {
    }

    /// <summary>The archive is not changed yet, so Save does nothing and reports that nothing was saved.</summary>
    public void Save(Action<bool> completed) => completed(false);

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
        _reading?.Cancel();
        _reading?.Dispose();
        _reading = null;

        // The view goes first, so that no read of its preview or its list reaches the document after it is closed.
        _view.Dispose();
        _document?.Dispose();
        _document = null;
    }

    // Reads the archive on a worker thread, and shows it on the UI thread when it is read. A read that is superseded or ends after the tab is disposed
    // gives its document back. A read that keeps the view remembers the folder and the cursor, which the view puts back in the new listing.
    private void StartRead(bool keep)
    {
        if (_disposed) return;
        _reading?.Cancel();
        _reading?.Dispose();
        var cancellation = new CancellationTokenSource();
        _reading = cancellation;
        int seq = ++_readSeq;
        _view.ShowReading(keep, System.IO.Path.GetFileName(_path));
        Task.Run(() => ArchiveDocument.Open(_path, cancellation.Token), cancellation.Token).ContinueWith(
            finished => _host.App.Invoke(() => Finished(seq, finished)),
            TaskScheduler.Default);
    }

    private void Finished(int seq, Task<ArchiveDocument> finished)
    {
        if (seq != _readSeq || _disposed)
        {
            if (finished.Status == TaskStatus.RanToCompletion) finished.Result.Dispose();
            return;
        }

        // The read has ended, so its token source is no longer needed, and it is disposed here.
        _reading?.Dispose();
        _reading = null;
        if (finished.Status == TaskStatus.RanToCompletion)
        {
            ArchiveDocument? old = _document;
            _document = finished.Result;
            _view.ShowDocument(finished.Result, _restoreState);
            _restoreState = null;
            old?.Dispose();
            Changed?.Invoke();
            return;
        }

        if (finished.Status == TaskStatus.Canceled) return;
        Exception? error = finished.Exception?.GetBaseException();
        _view.ShowFailure(error is ArchiveException or IOException ? error.Message : "The archive cannot be read.");
        Changed?.Invoke();
    }
}

/// <summary>The state of an archive tab that is kept with the workspace: the folder shown, and the entry under the cursor.</summary>
/// <param name="Version">The version of the state.</param>
/// <param name="Folder">The folder's path in the archive, with '/' between its parts. Empty for the root.</param>
/// <param name="Cursor">The name of the entry under the cursor, or null.</param>
internal sealed record ArchiveViewState(int Version, string Folder, string? Cursor);
