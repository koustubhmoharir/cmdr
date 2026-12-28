using System.Globalization;
using Cleanup.Core.Config;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>Owns the browser tab and the document sessions, and routes workspace actions on the UI thread.</summary>
public sealed partial class Workspace : Window, IEditorHost, IEditorHostFiles, IEditorHostReopen, IBrowserHost
{
    /// <summary>The title of the workspace with no document open, and of the directory browser, which has no frame to show it in: the terminal title is then the application's name.</summary>
    private const string AppTitle = "termex";

    private sealed class Tab(IEditorSession session, IEditorFactory? factory, string key)
    {
        public IEditorSession Session = session;
        // A detached references tab has a source path for display and navigation,
        // but no editor factory or file identity of its own.
        public IEditorFactory? Factory = factory;
        public string Key = key;
        public View? Focus;
        public string? WorkspaceId;
        public string? SavedView;

    }
    private readonly List<Tab> _tabs = [];
    private readonly IReadOnlyList<IEditorFactory> _factories;

    // The id of the cleanup editor, and the cleanup tab that was shown last: Clean up disk selects it again while it is open.
    private const string CleanupEditorId = "cleanup";
    private Tab? _lastCleanup;
    private readonly TabBar _bar = new() { Y = 0, Width = Dim.Fill(), Height = 1 };
    private readonly TabRule _rule = new() { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 };
    private readonly View _area = new() { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
    private readonly DropDownTitle _menu = new() { X = 0, Y = 0 };
    private readonly HintsLine _overlay = new() { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1, Visible = false };
    private IReadOnlyList<TabBarItem> _barItems = [];
    private string? _closeText;
    private string? _infoText;
    private readonly Stack<(IEditorSession Session, Action Position)> _back = new();
    private readonly Stack<(IEditorSession Session, Action Position)> _forward = new();
    private Action? _cancelClose;
    // The sessions with running work that said yes to the close in progress, and are not finished or released yet (see CloseSet).
    private readonly List<(Tab Tab, IEditorRunningWork Work)> _asked = [];
    // The shown document, or null while a permanent browser is shown.
    private Tab? _active;
    private bool _closing;
    // The browser tabs, in the tab order, which is the order of the tab row. _browser is the one shown, or the one shown last.
    private readonly List<BrowserView> _browsers = [];
    private BrowserView _browser;
    private bool _browserShown;
    private bool _browserEverShown;
    private BrowserView? _temporaryBrowser;
    private ReferenceRule? _browserRule;
    private int? _browserHeight;
    private readonly List<BrowserView> _pendingBrowserDisposals = [];
    // The browser that started the file job, whose questions and report are shown there while it is shown (see JobBrowser).
    private BrowserView? _jobBrowser;
    private readonly string _launchDirectory;
    private readonly RecentFiles? _recent;
    // The keys of the Recent files folders that are collapsed. They last for the session, so a folder stays collapsed when the find opens again.
    private readonly HashSet<string> _recentCollapsed = new(PathComparison.Comparer);
    // The settings the browser's formats are saved in, and the formats the browser's columns show.
    private readonly TermexSettings _settings;
    private readonly LanguageController _languages;
    private FileListFormats _formats;
    private bool _openError;
    // The file job of the browser's copies, moves and deletes, and its status at the right end of the tab row.
    private readonly FileJobRunner _jobs;
    private readonly JobStatusView _jobStatus = new() { X = 0, Y = 0, Height = 1, Width = 0, Visible = false };
    private int _jobStatusWidth;
    // The conflict the user left unanswered with Esc: it is not asked again until the browser is shown again or the status is clicked.
    private FileConflict? _deferredQuestion;
    private ConflictBatch? _deferredBatch;
    private ConflictBatch? _showingBatch;
    // The same for the items a Trash job could not move to the Trash.
    private IReadOnlyList<FileJobError>? _deferredSetAside;
    // What runs once the running job has ended, when the workspace is quitting and waits for the job to stop.
    private Action? _whenJobDone;
    // The timer that checks again for a question or a report that a dialog kept off the browser tab.
    private static readonly TimeSpan RecheckInterval = TimeSpan.FromMilliseconds(250);
    private object? _recheck;
    private bool _quitting;
    private bool _disposed;
    /// <summary>Receives terminal actions, their working directory, and the view of the tab they act for (the browser or the shown document).</summary>
    internal Action<TerminalAction, string, View?>? TerminalActionRequested { get; set; }
    public new IApplication App { get; }
    internal IReadOnlyList<IEditorSession> Sessions => _tabs.Select(t => t.Session).ToArray();
    internal IReadOnlyList<BrowserView> Browsers => _browsers;
    internal BrowserView? TemporaryBrowser => _temporaryBrowser;
    internal IEditorSession? Active => _active?.Session;
    internal Func<IEditorSession, int?>? ClosePrompt { get; set; }
    internal Action<string>? ReportError { get; set; }
    internal FileJobRunner Jobs => _jobs;

    /// <summary>
    /// Asks about a conflict that the job waits for, in the browser's tab. The callback receives the answer, or null when the question is left
    /// unanswered. Replaced by tests.
    /// </summary>
    internal Action<FileConflict, Action<ConflictAnswer?>> ConflictPrompt { get; set; }
    internal Action<ConflictBatch, Action<ConflictResolution?>> BatchPrompt { get; set; }

    /// <summary>
    /// Asks, in the browser's tab, whether to delete the items that a Trash job could not move to the Trash. The callback receives true to delete them,
    /// false to leave them, or null when the question is left unanswered. Replaced by tests.
    /// </summary>
    internal Action<IReadOnlyList<FileJobError>, Action<bool?>> SetAsidePrompt { get; set; }

    /// <summary>Shows, in the browser's tab, the problems of a job that ended with errors, and calls the callback when they are closed. Replaced by tests.</summary>
    internal Action<string, IReadOnlyList<FileJobError>, Action> ProblemsPrompt { get; set; }

    /// <summary>Chooses the editor of a file from the editors offered, beside the anchor when there is one. Null when cancelled. Replaced by tests.</summary>
    internal Func<IReadOnlyList<IEditorFactory>, System.Drawing.Rectangle?, IEditorFactory?> EditorPrompt { get; set; }

    /// <summary>Asks about a running job on quit or a server losing its last document. Replaced by tests.</summary>
    internal Func<string, string, string[], int?> StopPrompt { get; set; }

    /// <summary>
    /// Asks what to do with an open find before an explicit path reveal replaces it. The answer is the index of the
    /// button, or null when cancelled. Replaced by tests.
    /// </summary>
    internal Func<string, string, string[], int?> FindPrompt { get; set; }

    public Workspace(IApplication app, IEnumerable<IEditorFactory> factories, string directory)
        : this(app, factories, directory, LoadRecent(), trusted: TrustedFolders.ForCodeExecution()) { }

    private static RecentFiles? LoadRecent()
    {
        string? path = RecentFiles.DefaultStorePathFor("termex");
        return path == null ? null : RecentFiles.Load(path);
    }

    /// <param name="job">Runs a file job. Null runs <see cref="FileJob.Run"/>; a test replaces it.</param>
    internal Workspace(
        IApplication app,
        IEnumerable<IEditorFactory> factories,
        string directory,
        RecentFiles? recent,
        Func<FileJobRequest, IFileJobHost, FileJobProgress, CancellationToken, FileJobResult>? job = null,
        TrustedFolders? trusted = null)
    {
        App = app;
        WriteRaw = sequence => App.Driver?.WriteRaw(sequence);
        _factories = factories.ToArray();
        _launchDirectory = Path.GetFullPath(directory);
        _recent = recent;
        _settings = TermexSettings.Load(TermexSettings.PathFor(recent));
        _languages = new LanguageController(this, TermexSettings.PathFor(recent), trusted);
        _formats = _settings.Formats;
        _jobs = new FileJobRunner(app, GuardFileOperation, job);
        _jobs.Changed += JobChanged;
        _jobStatus.Clicked += JobStatusClicked;
        // The job's questions and report are shown in the browser that started the job, which is the shown one when they are asked (see ShowPending).
        BatchPrompt = (batch, answered) => ConflictPrompts.Ask(app, (View?)_jobArchive?.ArchiveView ?? JobBrowser, batch, _formats.Modified, answered);
        ConflictPrompt = (conflict, answered) => ConflictDialog.Ask(app, JobView, conflict, _formats.Modified, answered);
        SetAsidePrompt = (items, answered) => Confirm.Choose(app, JobView, "Delete", SetAsideQuestion(items), ["Delete _permanently", items.Count == 1 ? "_Leave it" : "_Leave them"], choice =>
            answered(choice switch
            {
                0 => true,
                1 => false,
                _ => null,
            }));
        ProblemsPrompt = (title, errors, closed) => ProblemsDialog.Show(app, JobView, title, errors, closed);
        StopPrompt = (title, message, choices) => Confirm.Choose(app, title, message, choices);
        FindPrompt = (title, message, choices) => Confirm.Choose(app, title, message, choices);
        EditorPrompt = ChooseEditor;
        X = 0;
        Y = 0;
        Width = Dim.Fill();
        Height = Dim.Fill();

        // No frame, as the other apps' windows: the screen is the tab row, the rule under it and the editor. The title is still set (see Refresh), and the border
        // view emits it as the terminal title.
        BorderStyle = LineStyle.None;
        _menu.Show("termex", false);
        _menu.Clicked += Menu;
        _bar.X = Pos.Right(_menu);
        _bar.TabSelected += BarSelected;
        _bar.TabCloseRequested += index =>
        {
            if (index >= _browsers.Count) Close(_tabs[index - _browsers.Count].Session);
            else if (_browsers.Count > 1) CloseBrowser(_browsers[index]);
        };
        _bar.TabContextRequested += range =>
        {
            if (range.Tab < _browsers.Count) BrowserContext(_browsers[range.Tab], range);
            else Context(_tabs[range.Tab - _browsers.Count], range);
        };

        // The first browser is the first tab. It is hidden until it is selected. The last browser left is never closed.
        _browser = AddBrowser(_launchDirectory, 0);

        // The overlay is added after the area, so it covers the active editor's last row while it is shown.
        Add(_area, _overlay, _rule, _bar, _jobStatus, _menu);
        App.Keyboard.KeyDown += GlobalKey;
        App.Mouse.MouseEvent += OnMouse;
    }

    private void OnMouse(object? sender, Mouse mouse)
    {
        if (mouse.IsPressed && App.TopRunnableView == this) ClearInfo();
        if (_temporaryBrowser is not { } temporary || _active is not { } active || App.TopRunnableView != this
            || App.Popovers?.GetActivePopover() is { Visible: true } || HasVisibleDialog()
            || (mouse.Flags & (MouseFlags.LeftButtonPressed | MouseFlags.LeftButtonClicked | MouseFlags.LeftButtonDoubleClicked | MouseFlags.LeftButtonTripleClicked)) == 0) return;

        // Hint clicks synthesize a key, so focus the pane owning the line before it dispatches that key.
        if (mouse.View == temporary.Hints && temporary.Hints.FrameToScreen().Contains(mouse.ScreenPosition))
            temporary.SetFocus();
        else if (mouse.View is HintsLine && active.Session.View.FrameToScreen().Contains(mouse.ScreenPosition))
            active.Session.View.SetFocus();
    }

    private void GlobalKey(object? sender, Key key)
    {
        if (App.TopRunnableView != this || App.Popovers?.GetActivePopover() is { Visible: true } || key.Handled) return;
        ClearInfo();
        if (_closing) { if (key == Key.Esc) _cancelClose?.Invoke(); key.Handled = true; return; }
        if ((key == Key.L.WithCtrl.WithShift || ((_browserShown || _temporaryBrowser?.HasFocus == true) && key == BrowserView.ServersKey))
            && DialogScope.Of(_temporaryBrowser?.HasFocus == true ? _temporaryBrowser : _browserShown ? _browser : Active?.View)?.HasOpenDialog != true)
        {
            key.Handled = true;
            _languages.ShowServers();
            return;
        }
        if ((key == Key.F6 || key == Key.O.WithCtrl || key == Key.P.WithCtrl) && HasVisibleDialog()) return;
        if (HandleReferencePreviewKey(key)) { key.Handled = true; return; }
        if (key == Key.F6 && _temporaryBrowser is { } temporary && _active != null)
        {
            if (temporary.HasFocus) _active.Session.View.SetFocus();
            else temporary.SetFocus();
            key.Handled = true;
            return;
        }
        if (key == Key.F6 && Active is TextEditorSession text && DockedReferences is { Visible: true } dock)
        {
            if (dock.HasFocus) text.Editor.Area.SetFocus();
            else dock.SetFocus();
            key.Handled = true;
            return;
        }
        if (key == Key.T.WithCtrl && _temporaryBrowser is { HasFocus: true } temp && DialogScope.Of(temp)?.HasOpenDialog != true)
        {
            OpenBrowserTab(temp);
            key.Handled = true;
            return;
        }
        if (_temporaryBrowser?.HasFocus != true && Active is TextEditorSession { Code: { } code } && code.HandleKey(key))
        {
            key.Handled = true;
            return;
        }
        // Ctrl+P is free in every editor termex hosts (it is dbx's Open, but dbx is not hosted). It takes over the lists' emacs-style Ctrl+P (Up),
        // which the arrow keys cover.
        if (key == Key.O.WithCtrl) ToggleBrowser();
        else if (key == Key.P.WithCtrl) ShowRecent();
        else if (key == Key.Q.WithCtrl) Quit();
        else if (key == Key.F4.WithCtrl) CloseCurrent();
        else if (key == Key.PageUp.WithCtrl) Shift(-1);
        else if (key == Key.PageDown.WithCtrl) Shift(1);
        else if (key == Key.S.WithCtrl && _temporaryBrowser?.HasFocus != true && _active?.Factory != null) Save(_active);
        else if (key == Key.F10) Menu();
        else return;
        key.Handled = true;
    }

    /// <summary>
    /// Opens a path in its editor, or selects the tab that has it. A missing file is created: with <paramref name="newFile"/> without a question,
    /// since the user asked for a new file of that name, else after the editor asks.
    /// </summary>
    internal bool Open(string path, string? editor = null, bool select = true, bool newFile = false, bool existingOnly = false)
    {
        if (_closing) return false;
        _openError = false;
        try
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full)) { Error($"Cannot open a directory as a document: {full}"); return false; }
            // Before an editor is chosen, since choosing one may read the file.
            if (SpecialFile.IsKnownNotRegular(full)) { Error(SpecialFile.Refusal(full)); return false; }
            string key = File.Exists(full) ? PhysicalPath.ResolveExisting(full) : PhysicalPath.Resolve(full);
            string? identity = FileIdentity.TryGet(key);
            Tab? existing = _tabs.FirstOrDefault(t => t.Factory != null && (PathComparer.Equals(t.Key, key)
                || PathComparer.Equals(t.Session.Path, full) || (identity != null && identity == FileIdentity.TryGet(t.Key))));
            if (existing != null)
            {
                if (editor != null && !string.Equals(existing.Factory!.Id, editor, StringComparison.OrdinalIgnoreCase))
                { Error($"{existing.Session.Path} is already open in {existing.Factory!.Name}. Close it before choosing another editor."); return false; }
                return !select || Select(existing);
            }
            IEditorFactory? factory = editor == null ? DefaultEditor(full) : _factories.FirstOrDefault(f => string.Equals(f.Id, editor, StringComparison.OrdinalIgnoreCase));
            if (factory == null) { Error($"No editor is available for {full}."); return false; }
            bool create = !File.Exists(full);
            if (create && existingOnly) { Error($"Target no longer exists: {full}"); return false; }
            if (create && !Directory.Exists(Path.GetDirectoryName(full))) { Error($"Directory does not exist: {Path.GetDirectoryName(full)}"); return false; }
            if (select && _active != null && !_active.Session.PrepareToLeave()) return false;
            FileCreation creation = !create ? FileCreation.None : newFile ? FileCreation.Confirmed : FileCreation.Ask;
            IEditorSession? session = factory.Open(this, full, creation);
            if (session == null) return false;
            if (session is ArchiveSession archive) ConnectArchive(archive);
            var tab = new Tab(session, factory, key);
            _tabs.Add(tab);
            session.Changed += Refresh;
            session.View.X = 0;
            session.View.Y = 0;
            session.View.Width = Dim.Fill();
            session.View.Height = Dim.Fill();
            session.View.Visible = false;

            // The document's dialogs are hosted in its tab, so the other tabs stay switchable while one is open.
            DialogScope.Mark(session.View);
            _area.Add(session.View);
            if (session is TextEditorSession text) _languages.Register(text);
            if (select && !Select(tab))
            {
                session.Changed -= Refresh;
                _area.Remove(session.View);
                _tabs.Remove(tab);
                session.Dispose();
                return false;
            }
            // The browser lists the folder of the first document, with that file selected, when it is first shown.
            if (!_restoringSession && !_browserEverShown && _tabs.Count == 1) _browser.StartAt(full);
            if (!create && !_restoringSession) RecordRecent(full);
            if (select && !create && editor == null && Refusal(factory, full) is { } refusal) ShowInfo(refusal);
            Refresh();
            QueueSession(TimeSpan.Zero);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { Error(ex.Message.Contains(path, StringComparison.Ordinal) ? ex.Message : $"{path}: {ex.Message}"); return false; }
    }
    private static StringComparer PathComparer => PathComparison.Comparer;
    private void Error(string message) { _openError = true; if (!_restoringSession) ShowError(message); }
    private void ShowError(string message) { if (ReportError != null) ReportError(message); else Confirm.Error(App, null, "Termex", message); }

    // Shows a document: the browser is hidden first, and the document's focus is restored. A document that is shown is left first.
    private bool Select(Tab tab)
    {
        if (_closing) return false;
        if (_active == tab)
        {
            CloseTemporaryBrowser();
            tab.Session.View.SetFocus();
            return true;
        }
        if (_active != null && !_active.Session.PrepareToLeave()) return false;
        CloseTemporaryBrowser();
        HideBrowser();
        HideActiveDocument();
        _active = tab;
        if (tab.Factory?.Id == CleanupEditorId) _lastCleanup = tab;
        tab.Session.View.Visible = true;
        tab.Session.Activate();
        if (tab.Focus?.SetFocus() != true) tab.Session.View.SetFocus();
        UpdateReferencesLayout();
        Refresh();
        QueueSession(TimeSpan.FromMilliseconds(300));
        return true;
    }

    // Hides the shown document, keeping its focus for when it is shown again.
    private void HideActiveDocument()
    {
        if (_active == null) return;
        CacheView(_active);
        _active.Focus = _active.Session.View.MostFocused;
        _active.Session.Deactivate();
        _active.Session.View.Visible = false;
        _active = null;
    }

    private void HideBrowser()
    {
        if (!_browserShown) return;
        if (_sessionWriter != null) _browser.SavedView = _browser.CaptureSession();
        _browser.Deactivate();
        _browser.Visible = false;
        _browserShown = false;
    }

    // Ctrl+PgUp and Ctrl+PgDn cycle through the browsers and the documents, wrapping. The tab row lists the browsers first, then the documents.
    private void Shift(int delta)
    {
        if (_closing) return;
        int browsers = _browsers.Count;
        int count = browsers + _tabs.Count;
        int current = ShownIndex();
        if (current < 0) { Browse(); return; }
        int next = (current + delta + count) % count;
        if (next < browsers) ShowBrowser(_browsers[next]);
        else Select(_tabs[next - browsers]);
    }

    // The tab row's index of the shown tab: a browser's, or a document's after the browsers, or -1 when none is shown.
    private int ShownIndex() =>
        _browserShown ? _browsers.IndexOf(_browser) : _active == null ? -1 : _browsers.Count + _tabs.IndexOf(_active);

    private void BarSelected(int index)
    {
        if (index < _browsers.Count) ShowBrowser(_browsers[index]);
        else Select(_tabs[index - _browsers.Count]);
    }

    private void Refresh()
    {
        string[] browserLabels = BrowserTabLabels();
        var items = new List<TabBarItem>();
        for (int i = 0; i < _browsers.Count; i++)
        {
            // The search of the Find in files is named only when there are several browsers, as the folder alone tells one browser apart.
            string? search = _browsers.Count > 1 ? _browsers[i].ContentSearchText : null;
            items.Add(new TabBarItem(BrowserTabText(browserLabels[i], search), false));
        }

        string[] labels = ShortestLabels(_tabs.Where(t => t.Factory != null).Select(t => t.Session.Path).ToArray());
        int nextLabel = 0;
        foreach (var tab in _tabs)
        {
            string label = tab.Session switch
            {
                ReferenceSession refs => refs.Label,
                ReadOnlyTextSession text => text.TabLabel,
                ToolSession tool => tool.Path,
                _ => labels[nextLabel++]
            };
            items.Add(new TabBarItem(label, tab.Session.IsDirty));
        }
        _barItems = items;
        _bar.Show(_barItems, ShownIndex());
        Title = _active == null ? AppTitle : _active.Session is ToolSession ? $"{_active.Session.Path} — {AppTitle}" : $"{_active.Session.Path} — {_active.Factory?.Name ?? "References"}";
    }

    // The labels of the browser tabs: the folder's name with a separator, such as docs/, and where the names are the same, the shortest parent suffix that
    // tells the folders apart (see ShortestLabels). A root shows as itself.
    private string[] BrowserTabLabels()
    {
        string[] folders = _browsers.Select(browser => Path.TrimEndingDirectorySeparator(browser.Folder)).ToArray();
        string[] names = ShortestLabels(folders);
        return _browsers.Select((browser, i) => Path.GetPathRoot(browser.Folder) == browser.Folder ? browser.Folder : names[i] + Path.DirectorySeparatorChar).ToArray();
    }

    /// <summary>
    /// The label of each path: its file name, and where names are the same and the paths differ, the shortest parent suffix that no other path with that
    /// name has. Equal paths get the same label. The paths are given as they are named, without a trailing separator. Pure.
    /// </summary>
    internal static string[] ShortestLabels(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        string[] labels = paths.Select(path => Path.GetFileName(path) ?? string.Empty).ToArray();
        for (int i = 0; i < labels.Length; i++)
        {
            string[] others = paths.Where(path => !PathComparer.Equals(path, paths[i]) && PathComparer.Equals(Path.GetFileName(path), labels[i])).ToArray();
            if (others.Length == 0) continue;
            string[] parts = paths[i].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (int n = 2; n <= parts.Length; n++)
            {
                string suffix = string.Join(Path.DirectorySeparatorChar, parts.TakeLast(n));
                if (others.All(path => !PathComparer.Equals(string.Join(Path.DirectorySeparatorChar, path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).TakeLast(n)), suffix))) { labels[i] = suffix; break; }
            }
        }

        return labels;
    }

    /// <summary>
    /// The label of a browser tab whose Find in files searches a text: the folder's label, then the text in quotes, in at most the width of a tab title. The
    /// text is cut first, to what the folder leaves and at least 8 columns, then the folder to what the text leaves. Without a text the label is the folder's.
    /// Pure.
    /// </summary>
    /// <param name="folderLabel">The label of the folder, as <see cref="BrowserLabel"/> gives it.</param>
    /// <param name="searchText">The text the Find in files searches, or null or blank when there is none.</param>
    internal static string BrowserTabText(string folderLabel, string? searchText)
    {
        ArgumentNullException.ThrowIfNull(folderLabel);
        if (string.IsNullOrWhiteSpace(searchText)) return folderLabel;

        // The space before the text and the two quotes, which always show.
        const int quotes = 3;
        string text = TextWidth.Truncate(searchText, Math.Max(8, TabBarLayout.MaxTitleWidth - TextWidth.Columns(folderLabel) - quotes));
        string folder = TextWidth.Truncate(folderLabel, TabBarLayout.MaxTitleWidth - quotes - TextWidth.Columns(text));
        return $"{folder} \"{text}\"";
    }

    // The browser's tab shows its folder's name with a separator, such as docs/; a root shows as itself.
    internal static string BrowserLabel(string folder)
    {
        if (Path.GetPathRoot(folder) == folder) return folder;
        return Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) + Path.DirectorySeparatorChar;
    }

    private void Save(Tab tab)
    {
        if (tab.Session is ArchiveSession { IsBusy: true }) ShowInfo(ArchiveSession.BeingSaved);
        if (tab.Factory == null || tab.Session.IsBusy) return;
        tab.Session.Save(ok =>
        {
            if (ok) RecordRecent(tab.Session.Path);
            Refresh();
        });
    }

    public void Close(IEditorSession session) => CloseSet(_tabs.Where(t => t.Session == session).ToArray(), [], false);

    // Reopen a document in another editor only if the close completed.
    void IEditorHostReopen.Reopen(IEditorSession session, string editorId)
    {
        Tab? tab = _tabs.FirstOrDefault(t => t.Session == session);
        if (tab == null || _closing) return;
        string path = session.Path;
        Close(session);
        if (!_tabs.Contains(tab)) Open(path, editorId);
    }
    public void Quit() => CloseSet(_tabs.ToArray(), _browsers.ToArray(), true);

    // Ctrl+F4 and the menus' Close: the shown document, or else the shown browser while there is more than one.
    private void CloseCurrent()
    {
        if (_active != null) Close(_active.Session);
        else if (_browserShown && _browsers.Count > 1) CloseBrowser(_browser);
    }

    // Closes a browser tab, which asks nothing about its find. The browser at the same index is shown when it was the shown one (see RemoveBrowsers).
    private void CloseBrowser(BrowserView browser) => CloseSet([], [browser], false);

    // The browsers but the first, which Close all and Close others from a document keep.
    private BrowserView[] ExceptFirstBrowser() => _browsers.Skip(1).ToArray();

    // Closes some tabs and browsers, or quits. The unsaved changes of each document target are settled first. Then the running work of the sessions that
    // have it is asked about, the running job is stopped on quit, and the sessions finish their running work in turn. A step that refuses abandons the
    // close with the tab of the refusal selected, and the sessions asked about are released (see ReleaseAsked). The browsers are removed when every
    // document has finished; a quit leaves them to Dispose.
    private void CloseSet(Tab[] targets, BrowserView[] browsers, bool quit)
    {
        if (_closing) return;
        _closing = true;
        View? previousFocus = MostFocused;
        var revisions = new Dictionary<Tab, long>();
        Action? stopWaiting = null;
        void RestoreInput()
        {
            stopWaiting?.Invoke();
            stopWaiting = null;
            _cancelClose = null;
            _whenJobDone = null;
            _closing = false;
            _area.Enabled = true;
            if (_temporaryBrowser != null) _temporaryBrowser.Enabled = true;
            if (_references != null) _references.Enabled = true;
            _bar.Enabled = true;
            _menu.Enabled = true;
            ShowCloseProgress(null);
            previousFocus?.SetFocus();
            Refresh();

            // Last: a released session goes on with the starts it held, which may open a dialog.
            ReleaseAsked();
        }
        void Abort(Tab? tab)
        {
            RestoreInput();
            if (tab != null) Select(tab);
        }
        int generation = 0;
        bool stopping = false;
        bool asked = false;
        _cancelClose = () => { generation++; Abort(null); };

        // The dialogs open over the targets and the browsers are cancelled first, as Esc would, so their answers are settled before the tabs are asked about. A
        // callback that opens another dialog keeps its tab, which is then selected so the user sees the dialog.
        foreach (Tab t in targets)
        {
            if (DialogScope.Of(t.Session.View)?.CancelAll() == false) { Abort(t); return; }
        }
        foreach (BrowserView browser in browsers)
        {
            if (DialogScope.Of(browser)?.CancelAll() == false) { Abort(null); ShowBrowser(browser); return; }
        }
        foreach (Tab t in targets)
        {
            if (!t.Session.PrepareToLeave()) { Abort(t); return; }
        }
        _area.Enabled = false;
        if (_temporaryBrowser != null) _temporaryBrowser.Enabled = false;
        if (_references != null) _references.Enabled = false;
        _bar.Enabled = false;
        _menu.Enabled = false;

        // The steps after the unsaved changes of every target are settled. They run again when a running job has ended, and then only the checks and the
        // finishing run: the questions are asked once.
        void CloseTargets()
        {
            Tab? changed = targets.FirstOrDefault(t => t.Session.IsBusy || t.Session.Revision != revisions[t]);
            if (changed != null) { Abort(changed); return; }

            // The running work is asked about first, before anything is stopped, so that a refusal of any session stops nothing.
            if (!asked)
            {
                asked = true;
                foreach (Tab t in targets)
                {
                    if (t.Session is not IEditorRunningWork work) continue;
                    if (!work.AskToClose(quit ? "Quit" : "Close")) { Abort(t); return; }
                    _asked.Add((t, work));
                }
            }

            // A running job is stopped on quit, and the quit waits until it has ended, so that its temporary files are removed.
            if (quit && _jobs.IsRunning)
            {
                if (!stopping)
                {
                    if (StopPrompt("Quit", StillRunning(), ["_Stop and quit", "_Cancel"]) != 0) { Abort(null); return; }
                    stopping = true;
                    _jobs.Cancel();
                }

                // The job may have ended while the question was open, and then nothing is left to wait for.
                if (_jobs.IsRunning)
                {
                    ShowCloseProgress("Cancelling…");
                    _whenJobDone = CloseTargets;
                    return;
                }
            }

            // Decide once per affected project before committing any close. Quit always shuts down all servers.
            Action? settleServers = null;
            if (!quit && !_languages.PrepareClose(targets.Select(t => t.Session), out settleServers))
            {
                Abort(null);
                return;
            }

            // Each session finishes its running work in turn. One that keeps its tab stops the close, and the sessions not finished yet are released.
            while (_asked.Count > 0)
            {
                (Tab tab, IEditorRunningWork work) = _asked[0];
                _asked.RemoveAt(0);
                if (!work.FinishClose()) { Abort(tab); return; }
            }

            if (quit) QueueSession(TimeSpan.Zero, committing: true);
            settleServers?.Invoke();
            int oldIndex = _active == null ? 0 : _tabs.TakeWhile(t => t != _active).Count(t => !targets.Contains(t));
            bool activeClosed = _active != null && targets.Contains(_active);

            if (activeClosed) CloseTemporaryBrowser();
            if (activeClosed) { _active!.Session.Deactivate(); _active = null; previousFocus = null; }
            foreach (Tab t in targets)
            {
                t.Session.Changed -= Refresh;
                _area.Remove(t.Session.View);
                _tabs.Remove(t);
                t.Session.Dispose();
            }

            // A job that an archive tab started goes to the browser from now on, as the questions of a job do when its browser is closed.
            if (_jobArchive is { } closedArchive && targets.Any(t => ReferenceEquals(t.Session, closedArchive))) _jobArchive = null;
            if (!quit)
            {
                // The focus cannot go back to a view of a closed browser.
                if (_browserShown && browsers.Contains(_browser)) previousFocus = null;
                RemoveBrowsers(browsers);
            }

            RestoreInput();
            PruneHistory();

            // The neighbour of the closed document is shown while documents remain; when none remain, the browser is.
            if (activeClosed && _tabs.Count > 0) Select(_tabs[Math.Min(oldIndex, _tabs.Count - 1)]);
            Refresh();
            if (!quit) QueueSession(TimeSpan.Zero, committing: true);
            if (quit)
            {
                _quitting = true;
                App.RequestStop(this);
            }
            else if (_active == null && !_browserShown) ShowBrowser(_browser);
            else ShowPending(); // The shown browser may have become the job's, whose own was closed.
        }

        void Next(int index)
        {
            if (index == targets.Length) { CloseTargets(); return; }
            Tab tab = targets.FirstOrDefault(t => t.Session.IsBusy) ?? targets[index];
            if (tab.Session.IsBusy)
            {
                int waiting = generation;
                void Changed()
                {
                    if (waiting != generation || !_closing) { tab.Session.Changed -= Changed; return; }
                    if (!tab.Session.IsBusy) { stopWaiting?.Invoke(); stopWaiting = null; Next(index); }
                }
                tab.Session.Changed += Changed;
                stopWaiting = () => tab.Session.Changed -= Changed;
                ShowCloseProgress($"Waiting for {tab.Session.Path} — Esc cancels close");
                return;
            }
            tab = targets[index];
            if (tab.Session.IsDirty || tab.Session.LossWarning != null)
            {
                int? decision;
                if (ClosePrompt != null) decision = ClosePrompt(tab.Session);
                else if (!tab.Session.IsDirty)
                    decision = Confirm.Choose(App, "Close document", Confirm.FileQuestion(tab.Session.Path, "Close this document?", tab.Session.LossWarning), "_Close", "_Cancel") == 0 ? 1 : 2;
                else decision = Confirm.Choose(App, "Close document", Confirm.FileQuestion(tab.Session.SavePath, "Save changes?", tab.Session.LossWarning ?? "Discard removes your unsaved edits."), "_Save", "_Discard", "_Cancel");
                if (decision is null or 2) { Abort(tab); return; }
                if (decision == 0)
                {
                    int saving = generation;
                    long beforeSave = tab.Session.Revision;
                    ShowCloseProgress($"Saving {tab.Session.Path} — Esc cancels close");
                    tab.Session.Save(ok =>
                    {
                        if (saving != generation || !_closing) return;
                        if (!ok || tab.Session.Revision != beforeSave || tab.Session.IsDirty)
                        {
                            Abort(tab);
                            return;
                        }
                        RecordRecent(tab.Session.Path);
                        revisions[tab] = tab.Session.Revision;
                        Next(index + 1);
                    });
                    return;
                }
            }
            revisions[tab] = tab.Session.Revision; Next(index + 1);
        }
        Next(0);
    }

    // Releases the sessions that were asked about their running work and are not finished: each gets CancelClose once. A session leaves the list before
    // it is finished, so that its FinishClose is its only release.
    private void ReleaseAsked()
    {
        var pending = _asked.ToArray();
        _asked.Clear();
        foreach ((_, IEditorRunningWork work) in pending) work.CancelClose();
    }

    public void Browse() => ShowBrowser(_browser);
    void IEditorHost.Browse() => ToggleBrowser();

    private bool HasVisibleDialog() =>
        DialogScope.Of(_browserShown ? _browser : Active?.View)?.HasOpenDialog == true
        || DialogScope.Of(_temporaryBrowser)?.HasOpenDialog == true
        || (_references is { Visible: true } && DialogScope.Of(_references)?.HasOpenDialog == true);

    private int BrowserHeight()
    {
        int max = Math.Max(1, Viewport.Height - 4);
        int initial = Viewport.Height < 12 ? max : (Viewport.Height - 3) / 2;
        return Math.Clamp(_browserHeight ?? initial, Math.Min(6, max), max);
    }

    private void ToggleBrowser()
    {
        if (_browserShown) { _browser.FocusList(); return; }
        if (_temporaryBrowser != null) { CloseTemporaryBrowser(); return; }
        OpenTemporaryBrowser();
    }

    private BrowserView? OpenTemporaryBrowser()
    {
        if (_closing || _active == null) return null;
        if (_temporaryBrowser != null) return _temporaryBrowser;
        string path = _active.Session.Path;
        string folder = _active.Session is ToolSession ? _launchDirectory : Path.GetDirectoryName(path) ?? _launchDirectory;
        var browser = new BrowserView(App, this, folder) { IsTemporary = true, X = 0, Y = 1, Width = Dim.Fill() };
        DialogScope.Mark(browser);
        _temporaryBrowser = browser;
        browser.ShowServerCount(_languages.RunningCount);
        browser.CopyTarget = CopyTargetOf(_active.Session, browser);
        _browserRule ??= new ReferenceRule(delta =>
        {
            int max = Math.Max(1, Viewport.Height - 4);
            int current = BrowserHeight();
            _browserHeight = Math.Clamp(current + delta, Math.Min(6, max), max);
            UpdateReferencesLayout();
        }) { X = 0, Width = Dim.Fill(), Height = 1 };
        if (_browserRule.SuperView == null) Add(_browserRule);
        Add(browser);
        if (_active.Session is not ToolSession) browser.StartAt(path);
        browser.Activate();
        UpdateReferencesLayout();
        browser.FocusList();
        return browser;
    }

    private void CloseTemporaryBrowser()
    {
        if (_temporaryBrowser is not { } browser) return;
        _temporaryBrowser = null;
        if (_jobBrowser == browser) _jobBrowser = _browser;
        DialogScope.Of(browser)?.CancelAll();
        browser.Deactivate();
        Remove(browser);
        _pendingBrowserDisposals.Add(browser);
        App.Invoke(() => { if (_pendingBrowserDisposals.Remove(browser)) browser.Dispose(); });
        UpdateReferencesLayout();
        _active?.Session.View.SetFocus();
    }

    /// <summary>
    /// Shows a browser tab, leaving the shown document first and hiding the browser shown before. The browser's list takes the focus when it is already
    /// shown. Returns false when the shown document refuses to be left.
    /// </summary>
    private bool ShowBrowser(BrowserView browser)
    {
        if (_closing) return false;
        if (_browserShown && _browser == browser)
        {
            browser.FocusList();
            return true;
        }

        if (_active != null && !_active.Session.PrepareToLeave()) return false;
        CloseTemporaryBrowser();
        HideActiveDocument();
        HideBrowser();
        _browser = browser;
        _browserShown = true;
        _browserEverShown = true;
        _browser.Visible = true;
        _browser.Activate();
        UpdateReferencesLayout();
        Refresh();

        // Coming back to a browser asks again about a question that was left unanswered.
        _deferredQuestion = null;
        _deferredBatch = null;
        _deferredSetAside = null;
        ShowPending();
        QueueSession(TimeSpan.FromMilliseconds(300));
        return true;
    }

    /// <summary>The browser that the file job's questions and report go to: the browser that started the job, or the one that took its place when it was closed (see RemoveBrowsers).</summary>
    private BrowserView JobBrowser => _jobBrowser ?? _browser;

    // Creates a browser tab for a folder, at an index of the tab row. Its dialogs are hosted in its tab, as a document's are, and it shows nothing until it is shown.
    private BrowserView AddBrowser(string folder, int index)
    {
        var browser = new BrowserView(App, this, folder) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false };
        DialogScope.Mark(browser);
        _area.Add(browser);
        _browsers.Insert(index, browser);
        browser.ShowServerCount(_languages.RunningCount);
        return browser;
    }

    // A new browser tab from the state of a browser: it is first in the tab row and shown. When the shown document refuses to be left, the tab is removed.
    // Returns the tab, or null when it was not shown.
    private BrowserView? OpenBrowserTab(BrowserView source)
    {
        if (_closing) return null;
        if (source == _temporaryBrowser)
        {
            if (_active != null && !_active.Session.PrepareToLeave()) return null;
            View? focus = source.MostFocused;
            _temporaryBrowser = null;
            Remove(source);
            HideActiveDocument();
            HideBrowser();
            source.IsTemporary = false;
            source.CopyTarget = null;
            source.Y = 0;
            source.Height = Dim.Fill();
            _area.Add(source);
            _browsers.Insert(0, source);
            _browser = source;
            _browserShown = true;
            _browserEverShown = true;
            UpdateReferencesLayout();
            if (focus?.SetFocus() != true) source.FocusList();
            Refresh();
            QueueSession(TimeSpan.Zero);
            return source;
        }
        BrowserView tab = AddBrowser(source.Folder, 0);
        tab.TakeStateFrom(source);
        if (ShowBrowser(tab)) return tab;
        RemoveBrowsers([tab]);
        return null;
    }

    // Removes the browser tabs that were closed, and disposes them. The shown browser, when it is among them, is hidden, and the browser that is last used takes
    // its place at the same index or the one before it, which the caller shows. The questions of a closed job browser are not lost: the
    // browser last used becomes the job's, for good so that no question is asked in two, and a deferred question is asked again there. Nothing is done for a quit, which leaves the browsers to Dispose.
    private void RemoveBrowsers(BrowserView[] closed)
    {
        if (closed.Length == 0) return;
        int index = _browsers.IndexOf(_browser);
        if (closed.Contains(_browser)) HideBrowser();
        foreach (BrowserView browser in closed)
        {
            _browsers.Remove(browser);
            _area.Remove(browser);
            browser.Dispose();
        }

        if (closed.Contains(_browser)) _browser = _browsers[Math.Min(index, _browsers.Count - 1)];
        if (_jobBrowser != null && closed.Contains(_jobBrowser))
        {
            _jobBrowser = _browser;
            _deferredQuestion = null;
            _deferredBatch = null;
            _deferredSetAside = null;
        }
    }

    private bool OpenFromBrowser(string path, string? editor = null, bool newFile = false)
    {
        if (Open(path, editor, newFile: newFile)) return true;
        if (_openError && editor == null && File.Exists(path) && Confirm.Choose(App, "Open file", $"Could not open {path}. Choose another editor?", "Open _with", "_Cancel") == 0)
            return OpenWith(path, null);
        return false;
    }

    /// <summary>
    /// Clean up disk: selects the cleanup tab that was shown last, else opens <c>cleanup.json</c> in the folder of the settings, with no question. A
    /// missing file is not recorded as recent, and the folder is made when it is missing.
    /// </summary>
    internal void OpenCleanup()
    {
        if (_closing) return;
        Tab? open = _lastCleanup is { } last && _tabs.Contains(last) ? last : _tabs.LastOrDefault(t => t.Factory?.Id == CleanupEditorId);
        if (open != null)
        {
            Select(open);
            return;
        }

        string? settings = TermexSettings.PathFor(_recent);
        if (settings == null) return;
        string path = Path.Combine(Path.GetDirectoryName(settings)!, CleanupConfig.FileName);
        try
        {
            UnixOwnership.CreateDirectory(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error(ex.Message);
            return;
        }

        Open(path, editor: CleanupEditorId, newFile: true);
    }

    // The default editor of a path: the first factory that matches it, in registration order, else the text editor. Each factory is asked in turn,
    // and asking stops at the first that matches, so a file is read only as far as that takes. Null when there is none.
    private IEditorFactory? DefaultEditor(string path) =>
        _factories.FirstOrDefault(f => f.Matches(path)) ?? _factories.FirstOrDefault(f => f.Id == "text");

    // What the factories before the default editor say about a file they do not take, though it would be expected of them.
    private string? Refusal(IEditorFactory chosen, string path) =>
        _factories.TakeWhile(f => f != chosen).OfType<IEditorFactoryRefusal>().Select(f => f.Refusal(path)).FirstOrDefault(message => message != null);

    // Open with: the default editor comes first, then the others in registration order.
    private bool OpenWith(string path, System.Drawing.Rectangle? anchor)
    {
        if (Directory.Exists(path) || _factories.Count == 0) return false;
        IEditorFactory? enter = DefaultEditor(path);
        IReadOnlyList<IEditorFactory> editors = enter is null ? _factories : [enter, .. _factories.Where(f => f != enter)];
        IEditorFactory? chosen = EditorPrompt(editors, anchor);
        return chosen is not null && Open(path, chosen.Id);
    }

    // The menu of the editors: beside the anchor when there is one, else centred. Cancelling chooses nothing.
    private IEditorFactory? ChooseEditor(IReadOnlyList<IEditorFactory> editors, System.Drawing.Rectangle? anchor)
    {
        IEditorFactory? chosen = null;
        var items = editors.Select(editor => new PaletteCommand(editor.Name, () => chosen = editor)).ToArray();
        if (anchor is { } area) CommandPalette.ShowContext(App, area, items);
        else CommandPalette.Show(App, items, singleClickAccepts: true);
        return chosen;
    }

    private void RecordRecent(string path) { _recent?.Add(path); _recent?.TrySave(); }

    private void ShowRecent()
    {
        if (_browserShown) { _browser.ShowRecentFind(context: null); return; }
        if (_temporaryBrowser is { } existing) { existing.ShowRecentFind(context: null); return; }
        if (OpenTemporaryBrowser() is not { } browser) return;
        string context = _active is { Session: not ToolSession } document ? Path.GetDirectoryName(document.Session.Path) ?? browser.Folder : browser.Folder;
        browser.ShowRecentFind(context);
    }

    /// <summary>
    /// Shows the browser that a find or a reveal goes to, and does the action in it. A browser whose active pane has an open find with text is asked first,
    /// before a document is left: Replace does the action in that browser, which replaces its find; New browser tab does it in a new tab from the
    /// browser's state, and the browser keeps its find; Cancel does nothing. Returns false when nothing was done.
    /// </summary>
    private bool GoToBrowser(BrowserView browser, Action<BrowserView> action)
    {
        if (browser.ActiveFind is not { } find)
        {
            if (!ShowBrowser(browser)) return false;
            action(browser);
            return true;
        }

        int? choice = FindPrompt("Find open", FindOpenMessage(browser, find), ["_Replace", "_New browser tab", "_Cancel"]);
        if (choice is null or 2) return false;
        if (choice == 0)
        {
            if (!ShowBrowser(browser)) return false;
            action(browser);
            return true;
        }

        if (OpenBrowserTab(browser) is not { } tab) return false;
        action(tab);
        return true;
    }

    // The question about an open find of a browser: its folder's label, and the text of the find cut to 40 columns, as a Find in files names it.
    private string FindOpenMessage(BrowserView browser, (string Text, bool InFiles) find)
    {
        string label = BrowserTabLabels()[_browsers.IndexOf(browser)];
        string text = TextWidth.Truncate(find.Text, 40);
        return find.InFiles
            ? $"{label} has an open Find in files for \"{text}\". Replace it?"
            : $"{label} has an open find for \"{text}\". Replace it?";
    }

    private void RunTerminalAction(TerminalAction action, string directory)
    {
        // The action is for the shown tab: its questions and errors are shown over it.
        if (TerminalActionRequested != null) TerminalActionRequested(action, directory, _temporaryBrowser?.HasFocus == true ? _temporaryBrowser : _browserShown ? _browser : _active?.Session.View);
        else Error("Terminal actions are unavailable in this session.");
    }

    /// <summary>After a program in the terminal ends: the shown document is activated again, or the shown browser reads its folder again.</summary>
    internal void ResumeAfterTerminal()
    {
        if (_browserShown) _browser.Refresh();
        else { _active?.Session.Activate(); _temporaryBrowser?.Refresh(); }
    }

    IReadOnlyList<string> IEditorHostFiles.OpenFiles => _tabs.Where(tab => tab.Factory != null).Select(tab => tab.Session.Path).ToList();

    void IEditorHostFiles.Reveal(string path)
    {
        if (_browserShown) GoToBrowser(_browser, browser => browser.Reveal(path));
        else OpenTemporaryBrowser()?.Reveal(path);
    }

    internal string? GuardFileOperation(string operation, string path)
    {
        try
        {
            string candidate = PhysicalPath.Resolve(path);
            string prefix = Path.TrimEndingDirectorySeparator(candidate) + Path.DirectorySeparatorChar;
            string? identity = FileIdentity.TryGet(candidate);
            foreach (Tab tab in _tabs.Where(tab => tab.Factory != null))
            {
                string key = PhysicalPath.Resolve(tab.Session.Path);
                if (PathComparer.Equals(candidate, key) || (key.Length >= prefix.Length && PathComparer.Equals(key[..prefix.Length], prefix))
                    || (identity != null && identity == FileIdentity.TryGet(key)))
                    return $"Cannot {operation}: {tab.Session.Path} is open.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return $"Cannot {operation}: {ex.Message}"; }
        return null;
    }
    public void Navigate(string path, string? fragment) => Jump(path, false, () =>
    {
        if (fragment != null && Active is IEditorNavigation destination) destination.GoToFragment(fragment);
    });

    internal void GoToCode(string path, int line, int column, Action? arrived = null) => Jump(path, true, () =>
    {
        if (Active is ILineNavigation nav) nav.GoToLine(line, column);
        if (Active is TextEditorSession text) text.Editor.Area.CenterCaretRow();
        arrived?.Invoke();
    });

    private void Jump(string path, bool existingOnly, Action move)
    {
        var previous = Capture();
        if (!Open(path, existingOnly: existingOnly)) return;
        AfterActivation(() =>
        {
            move();
            if (previous != null) { _back.Push(previous.Value); _forward.Clear(); }
        });
    }

    private void AfterActivation(Action move)
    {
        if (Active is TextEditorSession text)
            text.WhenReady(() => { if (!_disposed && Active == text) move(); });
        else move();
    }

    private (IEditorSession Session, Action Position)? Capture() =>
        _active?.Session is IEditorHistory nav ? (_active.Session, nav.CapturePosition()) : null;
    public void History(bool forward)
    {
        if (_closing) return;
        var source = forward ? _forward : _back;
        var destination = forward ? _back : _forward;
        while (source.Count > 0)
        {
            var item = source.Pop();
            Tab? tab = _tabs.FirstOrDefault(t => t.Session == item.Session);
            if (tab == null) continue;
            var current = Capture();
            if (!Select(tab)) { source.Push(item); return; }
            if (current != null) destination.Push(current.Value);
            AfterActivation(item.Position);
            return;
        }
    }
    private void PruneHistory()
    {
        void Prune(Stack<(IEditorSession Session, Action Position)> stack)
        {
            var keep = stack.Where(item => _tabs.Any(t => t.Session == item.Session)).Reverse().ToArray();
            stack.Clear();
            foreach (var item in keep) stack.Push(item);
        }
        Prune(_back);
        Prune(_forward);
    }

    // The dropdown under the title: the browser and the open documents first (the one shown marked with a dot), then the file commands, the tab
    // commands, the terminal actions and Quit. Focus goes to the document first, so a cancel leaves it there. The terminal actions start in the
    // browser's folder when the browser is shown, else in the document's folder.
    private void Menu()
    {
        if (_closing) return;
        if (_temporaryBrowser?.HasFocus != true) _active?.Session.View.SetFocus();
        string HereDirectory() => _temporaryBrowser is { HasFocus: true } pane ? pane.Folder
            : _browserShown || _active?.Session is ToolSession ? _browser.Folder
            : Path.GetDirectoryName(_active?.Session.Path) ?? _launchDirectory;
        Tab? active = _active;

        // The browsers come first, in tab order, with their Find in files text when there are several.
        var tabs = new List<PaletteCommand>();
        foreach (BrowserView browser in _browsers)
        {
            string search = _browsers.Count > 1 && browser.ContentSearchText is { } text ? $" \"{text}\"" : string.Empty;
            tabs.Add(new PaletteCommand($"{(_browserShown && browser == _browser ? "●" : " ")} {browser.Folder}{search}", () => ShowBrowser(browser), string.Empty));
        }

        tabs.AddRange(_tabs.Select(t => new PaletteCommand($"{(t == active ? "●" : " ")} {(t.Session is ReferenceSession refs ? refs.Label : t.Session.Path)}", () => Select(t))));
        var files = new List<PaletteCommand>();
        if (_workspaceIdentity != null) files.Add(new PaletteCommand($"Workspace: {_workspaceIdentity}" + (_sessionWriter?.Error == null ? "" : " (save failed)"), () => ShowInfo(_workspaceIdentity)));
        files.Add(new PaletteCommand("Open file…", ToggleBrowser, "^O"));
        files.Add(new PaletteCommand("Find and recent files", () => ShowRecent(), "^P"));
        files.Add(new PaletteCommand("Language servers", _languages.ShowServers, "^⇧L"));
        files.Add(new PaletteCommand("Manage trusted folders", _languages.ManageTrust));
        if (ServicesAvailable && !_tabs.Any(t => t.Session is ServicesSession)) files.Add(new PaletteCommand("Services", OpenServices));
        if (TermexSettings.PathFor(_recent) is not null) files.Add(new PaletteCommand("Clean up disk", OpenCleanup));
        if (_jobs.Kind is { } running) files.Add(new PaletteCommand(CancelJobText(running), _jobs.Cancel));
        var tabCommands = new List<PaletteCommand>
        {
            new("Previous tab", () => Shift(-1), "^PgUp"),
            new("Next tab", () => Shift(1), "^PgDn"),
        };
        if (active != null)
        {
            if (active.Factory != null) tabCommands.Add(new PaletteCommand("Save", () => Save(active), "^S"));
            tabCommands.Add(new PaletteCommand("Close", () => Close(active.Session), "^F4"));
            tabCommands.Add(new PaletteCommand("Close others", () => CloseSet(_tabs.Where(t => t != active).ToArray(), ExceptFirstBrowser(), false)));
        }
        else
        {
            if (_browsers.Count > 1) tabCommands.Add(new PaletteCommand("Close", () => CloseBrowser(_browser), "^F4"));
            if (_browsers.Count > 1 || _tabs.Count > 0) tabCommands.Add(new PaletteCommand("Close others", () => CloseOthersOfBrowser(_browser)));
        }
        if (_tabs.Count > 0 || _browsers.Count > 1) tabCommands.Add(new PaletteCommand("Close all", () => CloseSet(_tabs.ToArray(), ExceptFirstBrowser(), false)));
        if (active?.Factory != null) tabCommands.Add(new PaletteCommand("Copy file path…", ShowFilePathMenu, FilePathKeyText));
        var terminal = new List<PaletteCommand>
        {
            new("Open shell here", () => RunTerminalAction(TerminalAction.OpenShell, HereDirectory())),
            new("Run command…", () => RunTerminalAction(TerminalAction.RunCommand, HereDirectory())),
        };
        var quit = new List<PaletteCommand> { new("Quit", Quit, "^Q") };
        var anchor = _menu.ViewportToScreen(new System.Drawing.Point(0, _menu.Viewport.Height - 1));
        CommandPalette.ShowContext(App, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), tabs, files, tabCommands, terminal, quit);
    }

    // The right-click menu of a tab header: the file path items (copy a path of the tab's file, whether or not the tab is selected), then the close
    // commands.
    private void Context(Tab tab, TabBarRange range)
    {
        if (_closing) return;
        CommandPalette.ShowContext(App, TabAnchor(range),
            CopyPathItems(tab),
            [
                new PaletteCommand("Close", () => Close(tab.Session)),
                new PaletteCommand("Close others", () => CloseSet(_tabs.Where(t => t != tab).ToArray(), ExceptFirstBrowser(), false)),
                new PaletteCommand("Close all", () => CloseSet(_tabs.ToArray(), ExceptFirstBrowser(), false)),
            ]);
    }

    // The right-click menu of a browser's tab: the copy items of its folder, then Refresh, then the close commands. Close others closes every document and
    // every other browser, and Close all every document and every browser but the first. The browser is shown when the commands that keep it are chosen, so
    // that it is the one left shown.
    private void BrowserContext(BrowserView browser, TabBarRange range)
    {
        if (_closing) return;
        var refresh = new List<PaletteCommand> { new("Refresh", browser.Refresh) };
        var closing = new List<PaletteCommand>();
        if (_browsers.Count > 1) closing.Add(new PaletteCommand("Close", () => CloseBrowser(browser), "^F4"));
        if (_browsers.Count > 1 || _tabs.Count > 0) closing.Add(new PaletteCommand("Close others", () => CloseOthersOfBrowser(browser)));
        if (_tabs.Count > 0 || _browsers.Count > 1) closing.Add(new PaletteCommand("Close all", () => CloseSet(_tabs.ToArray(), ExceptFirstBrowser(), false)));
        CommandPalette.ShowContext(App, TabAnchor(range), ((IBrowserHost)this).CopyPathItems(browser.Folder), refresh, closing);
    }

    // Close others from a browser: the browser is shown first, so that it is the one left when the documents and the other browsers are closed.
    private void CloseOthersOfBrowser(BrowserView browser)
    {
        if (ShowBrowser(browser)) CloseSet(_tabs.ToArray(), _browsers.Where(other => other != browser).ToArray(), false);
    }

    // The screen area of a tab's header, which a menu for the tab opens under.
    private System.Drawing.Rectangle TabAnchor(TabBarRange range) =>
        new(_bar.ViewportToScreen(new System.Drawing.Point(range.Start, 0)), new System.Drawing.Size(range.End - range.Start, 1));

    private static readonly Key FilePathKey = Key.F1.WithShift;
    private const string FilePathKeyText = "⇧F1";

    /// <summary>Writes a raw sequence to the terminal: the application's driver. A test replaces it to capture the OSC 52 sequence.</summary>
    internal Action<string> WriteRaw { get; set; }

    // The items that copy a path of a tab's file (see FilePathMenu). The overlay line says what was copied, or that it is too large.
    private IReadOnlyList<PaletteCommand> CopyPathItems(Tab tab) =>
        tab.Factory == null ? [] : FilePathMenu.Commands(App, tab.Session.Path, sequence => WriteRaw(sequence), (text, _) => ShowInfo(text));

    // Shift+F1 and the dropdown's Copy file path…: the file path items alone, under the active tab's header. The editors do not handle the key
    // while they are hosted, so it reaches the workspace.
    private void ShowFilePathMenu()
    {
        if (_closing || _active?.Factory == null) return;
        int index = _browsers.Count + _tabs.IndexOf(_active);
        TabBarRange range = TabBarLayout.Layout(_barItems, _bar.Viewport.Width, index).Ranges.FirstOrDefault(r => r.Tab == index);
        CommandPalette.ShowContext(App, TabAnchor(range), CopyPathItems(_active));
    }

    // The overlay line shows the close progress, or else the info message. The progress is the workspace's own state and the info is cleared by
    // the next key or mouse press, so a press never takes the progress away.
    private void ShowCloseProgress(string? text)
    {
        _closeText = text;
        ShowOverlay();
    }

    internal void ShowInfo(string text)
    {
        _infoText = text;
        ShowOverlay();
    }

    private void ClearInfo()
    {
        if (_infoText == null) return;
        _infoText = null;
        ShowOverlay();
    }

    private void ShowOverlay()
    {
        string? text = _closeText ?? _infoText;
        if (text != null) _overlay.Show(text, message: true);
        _overlay.Visible = text != null;
    }

    protected override bool OnKeyDown(Key key)
    {
        // Shift+F1 reaches the workspace only when the editor did not handle it; the active tab's file path is shown.
        if (key == FilePathKey && _active != null) { ShowFilePathMenu(); return true; }
        // Esc belongs to the editor or the browser; an unhandled Esc must not trigger the framework quit binding.
        return key == Key.Esc || base.OnKeyDown(key);
    }

    // The status of the file job at the right end of the tab row. The tab row gives up the width the status takes.
    private void JobChanged()
    {
        if (_disposed) return;
        if (!ReferenceEquals(_jobs.Batch, _showingBatch)) _showingBatch = null;
        if (!ReferenceEquals(_jobs.Batch, _deferredBatch)) _deferredBatch = null;
        ShowJobStatus();
        ShowPending();
    }

    private void ShowJobStatus()
    {
        string? text = _jobs.Status;
        int width = text is null ? 0 : TextWidth.Columns(text) + 2;
        if (width != _jobStatusWidth)
        {
            _jobStatusWidth = width;
            _jobStatus.Width = width;
            _jobStatus.X = Pos.AnchorEnd(width);
            _bar.Width = Dim.Fill(width);
            _jobStatus.Visible = width > 0;
        }

        _jobStatus.Show(text ?? string.Empty, _jobs.NeedsAnswer || _jobs.Unseen is not null);
    }

    // A click on the status: a question or the problems take the browser tab, which then shows them. Otherwise a menu offers the file and the cancel.
    private void JobStatusClicked()
    {
        if (_closing || _disposed) return;
        if (_jobs.NeedsAnswer || _jobs.Unseen is not null)
        {
            _deferredQuestion = null;
            _deferredBatch = null;
            _deferredSetAside = null;
            ShowJobTab();
            ShowPending();
            return;
        }

        if (_jobs.Kind is not { } kind) return;
        var rows = new List<PaletteCommand>();
        if (_jobs.CurrentPath is { } path) rows.Add(new PaletteCommand(path, ShowJobTab) { Cut = FilePaths.CutMiddle });
        rows.Add(new PaletteCommand(CancelJobText(kind), _jobs.Cancel));
        CommandPalette.ShowContext(App, new System.Drawing.Rectangle(_jobStatus.ViewportToScreen(new System.Drawing.Point(0, 0)), new System.Drawing.Size(_jobStatusWidth, 1)), rows);
    }

    private string StillRunning() => $"A {FileJobRunner.Verb(_jobs.Kind ?? FileJobKind.Copy).ToLowerInvariant()} is still running.";

    private static string CancelJobText(FileJobKind kind) => $"Cancel {FileJobRunner.Verb(kind).ToLowerInvariant()}";

    // A question and the problems of a job are shown only on the tab of the browser that started the job, while it is shown, with no dialog over it. That
    // keeps them from opening over a document the user types in, and from being asked in two browsers. A question that was left unanswered with Esc is not
    // asked again here.
    private void ShowPending()
    {
        if (_disposed || _quitting || !JobShown) return;
        if (_closing || App.TopRunnableView != this || App.Popovers?.GetActivePopover() is { Visible: true } || DialogScope.Of(JobView)?.HasOpenDialog == true)
        {
            // A dialog is on top, a dialog is open over the browser tab, or a close is being decided, so the question or the report waits for it to end. The
            // status does not change then, so the check is made again from a timer, and only while something waits.
            if (_recheck is null && HasPending()) _recheck = App.AddTimeout(RecheckInterval, Recheck);
            return;
        }

        // Each question is answered in its callback, which runs once its dialog has closed. The job goes on from there, and the next question or report
        // is shown by the job's own change notice. While the dialog is open, the check above waits for it.
        if (_showingBatch is not null) return;
        if (_jobs.Batch is { } batch && !ReferenceEquals(batch, _deferredBatch))
        {
            _showingBatch = batch;
            BatchPrompt(batch, answer =>
            {
                if (!ReferenceEquals(_showingBatch, batch)) return;
                _showingBatch = null;
                if (!ReferenceEquals(_jobs.Batch, batch)) return;
                if (answer is null) _deferredBatch = batch;
                else _jobs.AnswerBatch(answer);
            });
            return;
        }

        if (_jobs.Question is { } question && !ReferenceEquals(question, _deferredQuestion))
        {
            ConflictPrompt(question, answer =>
            {
                if (answer is null) _deferredQuestion = question;
                else if (ReferenceEquals(_jobs.Question, question)) _jobs.Answer(answer);
            });
            return;
        }

        if (_jobs.SetAside is { } setAside && !ReferenceEquals(setAside, _deferredSetAside))
        {
            SetAsidePrompt(setAside, deletePermanently =>
            {
                if (deletePermanently is null) _deferredSetAside = setAside;
                else if (ReferenceEquals(_jobs.SetAside, setAside)) _jobs.AnswerSetAside(deletePermanently.Value);
            });
            return;
        }

        if (_jobs.Unseen is { } unseen)
        {
            ProblemsPrompt($"{FileJobRunner.Verb(unseen.Kind)} problems", unseen.Result.Errors, () =>
            {
                if (!_disposed) _jobs.MarkSeen();
            });
        }
    }

    // Whether a question is waiting to be asked, or a report to be shown.
    private bool HasPending() =>
        (_jobs.Batch is { } batch && !ReferenceEquals(batch, _deferredBatch) && _showingBatch is null)
        || (_jobs.Question is { } question && !ReferenceEquals(question, _deferredQuestion))
        || (_jobs.SetAside is { } setAside && !ReferenceEquals(setAside, _deferredSetAside))
        || _jobs.Unseen is not null;

    /// <summary>Ask separately about items that could not be moved to the Trash.</summary>
    internal static IReadOnlyList<DialogField> SetAsideQuestion(IReadOnlyList<FileJobError> items)
    {
        var fields = new List<DialogField>
        {
            new("", $"{Items(items.Count)} cannot go to the {TrashBin.Name}.", FieldKind.Heading)
        };
        foreach (var item in items.Take(3)) fields.Add(new("Path", item.Path, FieldKind.File));
        if (items.Count > 3) fields.Add(new("", $"and {items.Count - 3:N0} more"));
        if (items.Count == 1)
        {
            var item = items[0];
            string prefix = $"'{item.Path}' cannot go to the {TrashBin.Name}: ";
            string reason = item.Message.StartsWith(prefix, StringComparison.Ordinal) ? item.Message[prefix.Length..] : item.Message;
            fields.Add(new("Reason", reason));
        }
        fields.Add(new("", items.Count == 1 ? "Delete it permanently?" : "Delete them permanently?", FieldKind.Warning));
        return fields;
    }

    private bool Recheck()
    {
        _recheck = null;
        ShowPending();
        return false;
    }

    // The recent files follow the entries a job moved or removed. A source that no longer exists is removed from the recent files by a delete or a Trash, and
    // a move gives its entry the new path, when the moved entry exists there. The list is saved once, before the browser reads its folders again.
    private void FollowRecent(FileJobRequest request, FileJobResult result)
    {
        if (_recent is null) return;
        bool changed = false;
        foreach (var (from, to) in result.Renamed) changed |= _recent.Replace(from, to);
        foreach (string source in request.Sources)
        {
            if (result.Renamed.Any(pair => PathComparison.Comparer.Equals(pair.From, source))) continue;
            if (Path.Exists(source)) continue;
            string? target = request.Kind == FileJobKind.Move && request.Destination is { } destination
                ? Path.Join(destination, Path.GetFileName(source))
                : null;
            if (target is not null && Path.Exists(target)) changed |= _recent.Replace(source, target);
            else if (request.Kind is FileJobKind.Trash or FileJobKind.Delete) changed |= _recent.RemoveUnder(source);
        }

        if (changed) _recent.TrySave();
    }

    // A job that ended: its summary is shown, the panes are read again when the browser is shown (else its activation reads them), and a quit that
    // waits for the job goes on.
    private void FinishJob(FileJobRequest request, FileJobResult result)
    {
        if (_disposed) return;
        ShowInfo(JobSummary(request, result));
        FollowRecent(request, result);
        if (_browserShown) _browser.Refresh();
        if (request.RenameTo is not null) JobBrowser.FinishRenameJob(result);
        _temporaryBrowser?.Refresh();
        Action? resume = _whenJobDone;
        _whenJobDone = null;
        resume?.Invoke();
    }

    /// <summary>The line that says what a finished job did: the count, the destination, the skipped items, and whether it was cancelled.
    /// An extract looks at the disk once, to name the one folder it created; the other kinds are pure.</summary>
    internal static string JobSummary(FileJobRequest request, FileJobResult result)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(result);
        if (request.Kind == FileJobKind.Trash) return TrashSummary(result);
        if (request.Extract?.Selection is not null) return CopyOutSummary(request, result);
        if (request.Kind == FileJobKind.Extract) return ExtractSummary(request, result);
        // A cancelled merge can have transferred children without completing a top-level entry.
        if (result.Cancelled && result.Created.Count > result.Done + result.Skipped)
        {
            string operation = request.RenameTo is null ? FileJobRunner.Verb(request.Kind) : "Rename";
            return $"{operation} cancelled. Completed transfers were kept.";
        }
        if (request.RenameTo is not null)
        {
            string renamed = $"Renamed {Items(result.Done)}";
            return result.Cancelled ? $"Rename cancelled. {renamed}." : renamed;
        }
        string skipped = result.Skipped > 0 ? $", {result.Skipped.ToString("N0", CultureInfo.InvariantCulture)} skipped" : string.Empty;
        (string Capital, string Lower) past = request.Kind switch
        {
            FileJobKind.Copy => ("Copied", "copied"),
            FileJobKind.Move => ("Moved", "moved"),
            _ => ("Deleted", "deleted"),
        };
        if (!result.Cancelled)
        {
            return request.Kind == FileJobKind.Delete
                ? $"Deleted {Items(result.Done)}{skipped}"
                : $"{past.Capital} {Items(result.Done)} to {request.Destination}{skipped}";
        }

        string done = result.Done == 0 ? $"Nothing was {past.Lower}" : $"{Items(result.Done)} {(result.Done == 1 ? "was" : "were")} {past.Lower}";
        return $"{FileJobRunner.Verb(request.Kind)} cancelled. {done}{skipped}.";
    }

    // A copy out of an archive: the count, the archive's name, and the destination, as a copy says it. A cancel says how many were copied.
    private static string CopyOutSummary(FileJobRequest request, FileJobResult result)
    {
        string name = Path.GetFileName(request.Sources[0]);
        if (result.Cancelled) return result.Done == 0 ? "Copy cancelled. Nothing was copied." : $"Copy cancelled. {Items(result.Done)} {(result.Done == 1 ? "was" : "were")} copied.";
        string skipped = result.Skipped > 0 ? $", {result.Skipped.ToString("N0", CultureInfo.InvariantCulture)} skipped" : string.Empty;
        return $"Copied {Items(result.Done)} from {name} to {request.Destination}{skipped}";
    }

    // An extract: the archive's name, the one folder it made or else the target, and what was skipped. A cancel says whether the move had begun,
    // since a cancel before it leaves the target as it was. The folder test reads the disk, as the summary is built after the job ends.
    private static string ExtractSummary(FileJobRequest request, FileJobResult result)
    {
        string name = Path.GetFileName(request.Sources[0]);
        if (result.Cancelled)
        {
            return result.Created.Count > 0 ? "Extract cancelled. Completed transfers were kept." : "Extract cancelled. Nothing was extracted.";
        }

        if (result.Done == 0 && result.Skipped == 0 && result.Errors.Count > 0)
        {
            return $"Nothing was extracted from {name}";
        }

        string skipped = result.Skipped > 0 ? $", {result.Skipped.ToString("N0", CultureInfo.InvariantCulture)} skipped" : string.Empty;
        string where = result.Created.Count == 1 && Directory.Exists(result.Created[0]) ? result.Created[0] : request.Destination!;
        return $"Extracted {name} to {where}{skipped}";
    }

    // A Trash job: what went to the Trash, what was deleted permanently, and what was left in place. A cancelled job says so first.
    private static string TrashSummary(FileJobResult result)
    {
        string skipped = result.Skipped > 0 ? $", {result.Skipped.ToString("N0", CultureInfo.InvariantCulture)} skipped" : string.Empty;
        var parts = new List<string>();
        if (result.Done > 0) parts.Add($"moved {Items(result.Done)} to the {TrashBin.Name}");
        if (result.Deleted > 0) parts.Add($"deleted {Items(result.Deleted)} permanently");
        if (result.Left > 0) parts.Add($"left {Items(result.Left)} in place");
        string done = parts.Count == 0 ? "Nothing was deleted" : string.Join(", ", parts);
        done = char.ToUpperInvariant(done[0]) + done[1..];
        return result.Cancelled ? $"Delete cancelled. {done}{skipped}." : $"{done}{skipped}";
    }

    private static string Items(int count) => count == 1 ? "1 item" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} items";

    // The members the browser uses, as the workspace offers them to it.
    bool IBrowserHost.OpenFile(string path) => OpenFromBrowser(path);

    // The file opens as OpenFile does, and an editor that can go to a match goes to it; an editor that cannot is left where it opens.
    bool IBrowserHost.OpenFileAt(string path, SearchQuery query, int line, int column)
    {
        if (!OpenFromBrowser(path)) return false;
        if (_active?.Session is ILineNavigation navigation) navigation.GoToMatch(query, line, column);
        return true;
    }

    bool IBrowserHost.OpenNewScratchpad(string path) => OpenFromBrowser(path, "pad", newFile: true);
    bool IBrowserHost.OpenWith(string path, System.Drawing.Rectangle? anchor) => OpenWith(path, anchor);
    FileListFormats IBrowserHost.Formats => _formats;

    // The choice applies to every browser tab, each showing its columns in it, even when the file cannot be written, which the user is told about.
    void IBrowserHost.SetFormats(FileListFormats formats)
    {
        _formats = formats;
        if (!_settings.Save(formats)) ShowInfo("Could not save the format to the settings file. It applies until termex closes.");
        foreach (BrowserView browser in _browsers) browser.ShowFormats();
        _temporaryBrowser?.ShowFormats();
        foreach (ArchiveSession archive in _tabs.Select(t => t.Session).OfType<ArchiveSession>()) archive.ArchiveView.SetFormats(formats);
    }

    void IBrowserHost.RunTerminalAction(TerminalAction action, string directory) => RunTerminalAction(action, directory);
    void IBrowserHost.ShowInfo(string text) => ShowInfo(text);
    void IBrowserHost.ShowError(BrowserView browser, string message, Action? closed)
    {
        if (ReportError != null) { ReportError(message); closed?.Invoke(); }
        else Confirm.Error(App, browser, "Termex", message, closed);
    }
    void IBrowserHost.NewBrowserTab(BrowserView source) => OpenBrowserTab(source);
    void IBrowserHost.LeaveBrowser() => CloseTemporaryBrowser();
    IReadOnlyList<PaletteCommand> IBrowserHost.CopyPathItems(string path) =>
        FilePathMenu.Commands(App, path, sequence => WriteRaw(sequence), (text, _) => ShowInfo(text));
    string? IBrowserHost.GuardFileOperation(string operation, string path) => GuardFileOperation(operation, path);
    void IBrowserHost.BrowserChanged() { Refresh(); QueueSession(TimeSpan.FromMilliseconds(300)); }

    RecentSession IBrowserHost.RecentFiles(string folder) => new(
        _recent,
        folder,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        directory => RepoRoot.Nearest(directory, RepoRoot.HasGitEntry),
        File.Exists,
        Directory.Exists,
        _recentCollapsed);

    void IBrowserHost.Renamed(string oldPath, string newPath)
    {
        if (_recent is null || !_recent.Replace(oldPath, newPath)) return;
        _recent.TrySave();
    }

    // The job belongs to the browser that started it, which is set before the job starts, since its questions may be asked as it starts.
    bool IBrowserHost.StartFileJob(BrowserView browser, FileJobRequest request)
    {
        if (_closing) return false;
        BrowserView? previous = _jobBrowser;
        ArchiveSession? previousArchive = _jobArchive;
        _jobBrowser = browser;
        _jobArchive = null;
        if (_jobs.Start(request, result => FinishJob(request, result))) return true;
        _jobBrowser = previous;
        _jobArchive = previousArchive;
        ShowInfo(StillRunning());
        return false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (_sessionTimer != null) { App.RemoveTimeout(_sessionTimer); _sessionTimer = null; }
            // The job is stopped first. Its completion then changes nothing, since the workspace is going away.
            _disposed = true;
            CloseTemporaryBrowser();
            foreach (BrowserView pending in _pendingBrowserDisposals.ToArray()) pending.Dispose();
            _pendingBrowserDisposals.Clear();
            CloseReferences(false);
            _languages.Dispose();
            _jobs.Dispose();

            // The open dialogs of the tabs and the browser are cancelled before their views go, so no deferred teardown runs on a disposed view.
            foreach (Tab tab in _tabs) DialogScope.Of(tab.Session.View)?.CancelAll();
            foreach (BrowserView browser in _browsers) DialogScope.Of(browser)?.CancelAll();

            // A session of an unfinished close is not released but disposed below: a release would go on with the starts it held.
            _asked.Clear();
            App.Keyboard.KeyDown -= GlobalKey;
            App.Mouse.MouseEvent -= OnMouse;
            foreach (Tab tab in _tabs.ToArray())
            {
                tab.Session.Changed -= Refresh;
                _area.Remove(tab.Session.View);
                tab.Session.Dispose();
            }
            _tabs.Clear();
            foreach (BrowserView browser in _browsers.ToArray())
            {
                _area.Remove(browser);
                browser.Dispose();
            }
            _browsers.Clear();
        }
        base.Dispose(disposing);
    }
}
