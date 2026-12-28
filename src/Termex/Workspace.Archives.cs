using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>
/// The archive tabs of the workspace: an archive's entries open read-only in tabs of their own, a copy out or an extract of an archive runs as a job of
/// its tab, and the tab's split browser and formats are kept here. The split browser above an archive copies into it.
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

    // What Alt+C of the split browser above a document copies to: an archive takes files, into the folder it shows. A dialog of the archive takes the
    // focus, so it goes back to the browser when the dialog closes.
    private BrowserCopyTarget? CopyTargetOf(IEditorSession session, BrowserView browser) => session is ArchiveSession archive
        ? new BrowserCopyTarget("archive", paths => archive.AddFromDisk(paths, () =>
        {
            if (ReferenceEquals(_temporaryBrowser, browser)) browser.FocusList();
        }))
        : null;

    // Connects a new archive tab to the workspace: its entries, notices, jobs, split browser and formats come back here.
    private void ConnectArchive(ArchiveSession archive)
    {
        archive.TextRequested += entry => OpenArchiveText(archive, entry);
        archive.Notice += ShowInfo;
        archive.StartJob = request => StartArchiveJob(archive, request);
        archive.OtherFolder = () => ArchiveOtherFolder(archive);
        archive.SaveRequested += () =>
        {
            if (TabOf(archive) is { } tab) Save(tab);
        };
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

    // An entry's text is read on a worker thread, and its tab opens when the text is there. An entry that is already open selects its tab,
    // unless the entry changed since: then it is read again, and the new tab takes the place of the old one.
    private void OpenArchiveText(ArchiveSession archive, string entry)
    {
        if (_closing) return;
        ArchiveNode? node = archive.Document?.Listing.Find(entry);
        if (OpenEntryTab(archive, entry) is { } open && (node is not { Kind: ArchiveNodeKind.File } || IsCurrent(open, node)))
        {
            Select(open);
            return;
        }

        // A read that is under way is the one the entry's tab opens from, so a second request waits for it.
        if (archive.IsOpening(entry)) return;
        if (archive.Document is not { } document)
        {
            ShowInfo("The archive is still being read.");
            return;
        }

        if (node is not { Kind: ArchiveNodeKind.File })
        {
            ShowInfo($"{Path.GetFileName(entry)} is not a file of the archive.");
            return;
        }

        ArchiveSession.Opening opening = archive.BeginOpening(entry);
        CancellationToken token = opening.Token;
        Func<ArchiveListing, string, long?, CancellationToken, SourceText> read = archive.ReadText;
        ArchiveListing listing = document.Listing;
        Task.Run(() => read(listing, entry, node.Size, token))
            .ContinueWith(finished => App.Invoke(() => ArchiveTextRead(archive, opening, node, finished)), TaskScheduler.Default);
    }

    // The tab of an entry that is open, if any, which a request for the entry selects.
    private Tab? OpenEntryTab(ArchiveSession archive, string entry) =>
        _tabs.FirstOrDefault(t => t.Session is ReadOnlyTextSession text && text.ArchivePath == archive.Path && text.EntryPath == entry);

    // Whether the text in an entry's tab is that of the entry as it is now.
    private static bool IsCurrent(Tab tab, ArchiveNode node) => tab.Session is ReadOnlyTextSession text && text.Stamp == (node.Size, node.ModifiedUtc);

    // The text of an entry is read: its tab opens, unless the read was cancelled (by Esc, or the archive's tab was closed), or the entry's tab opened
    // while it was read. A tab with an older text of the entry is removed. When the user went to another tab meanwhile, that tab stays shown. A refusal
    // says to copy the file out.
    private void ArchiveTextRead(ArchiveSession archive, ArchiveSession.Opening opening, ArchiveNode node, Task<SourceText> finished)
    {
        string entry = node.Path;
        if (!archive.EndOpening(opening) || _closing || _disposed || TabOf(archive) is null) return;
        Tab? old = OpenEntryTab(archive, entry);
        bool background = !ReferenceEquals(_active?.Session, archive) && (old is null || !ReferenceEquals(_active, old));
        if (old is not null && IsCurrent(old, node))
        {
            if (!background) Select(old);
            return;
        }

        if (finished.Status == TaskStatus.RanToCompletion)
        {
            OpenTool(new ReadOnlyTextSession(this, archive.Path, entry, (node.Size, node.ModifiedUtc), finished.Result, TextDisplay), background);
            if (background) ShowInfo($"{Path.GetFileName(entry)} is open in a tab of its own.");
            if (old is null || ReferenceEquals(old, _active)) return;
            old.Session.Changed -= Refresh;
            _area.Remove(old.Session.View);
            _tabs.Remove(old);
            old.Session.Dispose();
            PruneHistory();
            Refresh();
            return;
        }

        string name = Path.GetFileName(entry);
        string reason = finished.Exception?.GetBaseException() is { } error and (TextFileException or ArchiveException or IOException)
            ? error.Message
            : "It cannot be read from the archive.";
        ShowInfo($"{reason} Copy {name} out of the archive to open it.");
    }
}
