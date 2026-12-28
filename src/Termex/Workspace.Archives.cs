using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>
/// The archive tabs of the workspace: an archive's entries open read-only in tabs of their own, a copy out or an extract of an archive runs as a job of
/// its tab, and the tab's split browser and formats are kept here.
/// </summary>
public sealed partial class Workspace
{
    // The archive tab that started the file job that runs, whose questions and report are shown there while it is shown, as the browser that started a job
    // shows them (see JobBrowser). Null for a browser's job, and after the tab that started the job is closed.
    private ArchiveSession? _jobArchive;

    // The view that the questions and the report of the job are shown over: the archive tab that started it, else the browser.
    private View JobView => (View?)_jobArchive?.ArchiveView ?? _browser;

    // Whether the questions and the report of the job can be shown now: the tab that started the job is the one shown, or the browser that does.
    private bool JobShown => _jobArchive is { } archive
        ? ReferenceEquals(_active?.Session, archive)
        : _browserShown && _browser == JobBrowser;

    // The tab of the archive, if it is still open.
    private Tab? TabOf(ArchiveSession archive) => _tabs.FirstOrDefault(t => ReferenceEquals(t.Session, archive));

    // The text display choices the entries' tabs share with the text editor.
    private TextDisplayOptions TextDisplay => _factories.OfType<TextEditorFactory>().FirstOrDefault()?.Display ?? new TextDisplayOptions();

    // Shows the tab that owns the job: the archive tab that started it, else the browser, as the status and the job's menu show it.
    private void ShowJobTab()
    {
        if (_jobArchive is { } archive)
        {
            if (TabOf(archive) is { } tab) Select(tab);
            return;
        }

        ShowBrowser(JobBrowser);
    }

    // The folder that the split browser above the archive's tab shows, when it is open over the tab. Null otherwise, so that the copy asks.
    private string? ArchiveOtherFolder(ArchiveSession archive) =>
        ReferenceEquals(_active?.Session, archive) ? _temporaryBrowser?.Folder : null;

    // The entries whose text is being read, by archive and entry, so that a second Enter on the same entry does not read it again.
    private readonly HashSet<string> _readingEntries = new(StringComparer.Ordinal);

    // Connects a new archive tab to the workspace: its entries, notices, jobs, split browser and formats come back here.
    private void ConnectArchive(ArchiveSession archive)
    {
        archive.TextRequested += entry => OpenArchiveText(archive, entry);
        archive.Notice += ShowInfo;
        archive.StartJob = request => StartArchiveJob(archive, request);
        archive.OtherFolder = () => ArchiveOtherFolder(archive);
        archive.FormatsChosen += formats => ((IBrowserHost)this).SetFormats(formats);
    }

    /// <summary>
    /// Starts a job of an archive tab: a copy out or the extract of the whole archive. The job belongs to the tab, which shows its questions and report
    /// while it is shown. Returns false, after telling the user, when another job is running.
    /// </summary>
    internal bool StartArchiveJob(ArchiveSession archive, FileJobRequest request)
    {
        if (_closing) return false;
        ArchiveSession? previous = _jobArchive;
        _jobArchive = archive;
        if (_jobs.Start(request, result => FinishJob(request, result))) return true;
        _jobArchive = previous;
        ShowInfo(StillRunning());
        return false;
    }

    // An entry's text is read on a worker thread, and its tab opens when the text is there. An entry that is already open selects its tab.
    private void OpenArchiveText(ArchiveSession archive, string entry)
    {
        if (_closing) return;
        if (OpenEntryTab(archive, entry) is { } open)
        {
            Select(open);
            return;
        }

        // A read that is under way is the one the entry's tab opens from, so a second request waits for it.
        string key = ReadKey(archive, entry);
        if (_readingEntries.Contains(key)) return;
        if (archive.Document is not { } document)
        {
            ShowInfo("The archive is still being read.");
            return;
        }

        ArchiveNode? node = document.Listing.Find(entry);
        if (node is not { Kind: ArchiveNodeKind.File })
        {
            ShowInfo($"{Path.GetFileName(entry)} is not a file of the archive.");
            return;
        }

        _readingEntries.Add(key);
        long? size = node.Size;
        Task.Run(() => ReadOnlyTextSession.ReadEntry(document, entry, size, CancellationToken.None))
            .ContinueWith(finished => App.Invoke(() => ArchiveTextRead(archive, entry, finished)), TaskScheduler.Default);
    }

    // The tab of an entry that is open, if any, which a request for the entry selects.
    private Tab? OpenEntryTab(ArchiveSession archive, string entry) =>
        _tabs.FirstOrDefault(t => t.Session is ReadOnlyTextSession text && text.ArchivePath == archive.Path && text.EntryPath == entry);

    private static string ReadKey(ArchiveSession archive, string entry) => archive.Path + "\0" + entry;

    // The text of an entry is read: its tab opens, unless the archive's tab was closed meanwhile, or the entry's tab opened while it was read. A refusal
    // says to copy the file out.
    private void ArchiveTextRead(ArchiveSession archive, string entry, Task<SourceText> finished)
    {
        _readingEntries.Remove(ReadKey(archive, entry));
        if (_closing || _disposed || TabOf(archive) is null) return;
        if (OpenEntryTab(archive, entry) is { } open)
        {
            Select(open);
            return;
        }

        if (finished.Status == TaskStatus.RanToCompletion)
        {
            OpenTool(new ReadOnlyTextSession(this, archive.Path, entry, finished.Result, TextDisplay));
            return;
        }

        string name = Path.GetFileName(entry);
        string reason = finished.Exception?.GetBaseException() is { } error and (TextFileException or ArchiveException or IOException)
            ? error.Message
            : "It cannot be read from the archive.";
        ShowInfo($"{reason} Copy {name} out of the archive to open it.");
    }
}
