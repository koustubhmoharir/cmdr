using Shared.Tui;

namespace Termex;

public sealed partial class Workspace
{
    private WorkspaceWriter? _sessionWriter;
    private bool _restoringSession;
    private string? _workspaceIdentity;
    private WorkspaceSession? _lastSnapshot;
    private string? _lastWriterError;
    private object? _sessionTimer;

    private static string BrowserId(BrowserView browser) => browser.WorkspaceId ??= Guid.NewGuid().ToString("N");
    private static string TabId(Tab tab) => tab.WorkspaceId ??= Guid.NewGuid().ToString("N");
    private static bool Persistent(Tab tab) => tab.Factory != null && tab.Session is not ToolSession;
    private void CacheView(Tab? tab)
    {
        if (_sessionWriter != null && tab != null && Persistent(tab) && tab.Session is IEditorViewState state) tab.SavedView = state.CaptureViewState();
    }

    internal void EnableSession(WorkspaceWriter writer, WorkspaceSession? state, string identity)
    {
        _sessionWriter = writer;
        _workspaceIdentity = identity;
        if (state != null) RestoreSession(state);
        else Browse();
        QueueSession(TimeSpan.Zero);
        _sessionTimer = App.AddTimeout(TimeSpan.FromMilliseconds(250), PollSession);
        SyntaxChoices.For(App).Changed += CacheLanguages;
    }

    // A choice of language can be made for the file of a hidden editor, from a preview, so the views of the text editors are taken again.
    private void CacheLanguages()
    {
        if (_restoringSession) return;
        foreach (Tab tab in _tabs.Where(t => t.Session is TextEditorSession)) CacheView(tab);
    }

    // Only the visible view moves. Cache its last state on tab switches so hidden editors
    // can keep pending positions without any need to lay them out or start their readers.
    private WorkspaceSession CaptureSession()
    {
        CacheView(_active);
        if (_browserShown) _browser.SavedView = _browser.CaptureSession();
        var tabs = new List<SavedTab>();
        tabs.AddRange(_browsers.Select(b => new SavedTab(BrowserId(b), null, null, b.SavedView ??= b.CaptureSession())));
        tabs.AddRange(_tabs.Where(Persistent).Select(t => new SavedTab(TabId(t), t.Session.Path, t.Factory!.Id, t.SavedView)));
        string? active = _browserShown ? BrowserId(_browser) : _active != null && Persistent(_active) ? TabId(_active) : null;
        bool numbers = _factories.OfType<TextEditorFactory>().FirstOrDefault()?.Display.LineNumbers ?? true;
        return new WorkspaceSession(active, BrowserId(_browser), ReadingPreferences.For(App).Wrap, numbers, tabs, ReadingPreferences.For(App).ReadingWidth);
    }

    private void QueueSession(TimeSpan delay, bool committing = false)
    {
        if (_sessionWriter == null || _restoringSession || _disposed || _quitting || (_closing && !committing)) return;
        WorkspaceSession state = CaptureSession();
        // Select can run before Open returns. A change to the tab list always takes priority
        // over the usual delay for a change of focus, even when both arrive in one snapshot.
        if (_lastSnapshot is not { } previous || !previous.Tabs.Select(t => t.Id).SequenceEqual(state.Tabs.Select(t => t.Id)))
            delay = TimeSpan.Zero;
        else if (previous with { Tabs = state.Tabs } != state)
            delay = TimeSpan.FromMilliseconds(Math.Min(300, delay.TotalMilliseconds));
        else if (previous.Tabs.SequenceEqual(state.Tabs)) return;

        _lastSnapshot = state;
        _sessionWriter.Queue(state, delay);
    }

    void IBrowserHost.SplitChanged() => QueueSession(TimeSpan.Zero);

    private bool PollSession()
    {
        if (_disposed || _quitting || _sessionWriter == null) return false;
        QueueSession(TimeSpan.FromMilliseconds(750));
        string? error = _sessionWriter.Error;
        if (error != null && error != _lastWriterError) ShowInfo("Workspace save failed: " + error);
        _lastWriterError = error;
        return true;
    }

    private void RestoreSession(WorkspaceSession state)
    {
        _restoringSession = true;
        int skipped = 0;
        try
        {
            ReadingPreferences.For(App).ReadingWidth = state.ReadingWidth;
            if (ReadingPreferences.For(App).Wrap != state.Wrap) ReadingPreferences.For(App).ToggleWrap();
            if (_factories.OfType<TextEditorFactory>().FirstOrDefault() is { } factory) factory.Display.LineNumbers = state.LineNumbers;
            var browsers = new Dictionary<string, BrowserView>();
            foreach (SavedTab saved in state.Tabs.Where(t => t.Path == null))
            {
                if (string.IsNullOrEmpty(saved.Id) || browsers.ContainsKey(saved.Id)) { skipped++; continue; }
                BrowserView browser = browsers.Count == 0 ? _browser : AddBrowser(_launchDirectory, _browsers.Count);
                if (browser.RestoreSession(saved.State, _launchDirectory)) skipped++;
                browser.SavedView = browser.CaptureSession();
                browser.WorkspaceId = saved.Id;
                browsers.Add(saved.Id, browser);
            }
            if (browsers.Count == 0) browsers[BrowserId(_browser)] = _browser;
            _browser = state.LastBrowser != null && browsers.TryGetValue(state.LastBrowser, out var lastBrowser) ? lastBrowser : _browsers[0];
            var docs = new Dictionary<string, Tab>();
            foreach (SavedTab saved in state.Tabs.Where(t => t.Path != null))
            {
                if (string.IsNullOrWhiteSpace(saved.Id) || string.IsNullOrWhiteSpace(saved.Path) || !Path.IsPathFullyQualified(saved.Path) || string.IsNullOrWhiteSpace(saved.Editor) || docs.ContainsKey(saved.Id) || browsers.ContainsKey(saved.Id)) { skipped++; continue; }
                // Workspaces can name the editor of the cleanup, which is not one of termex's: the file opens in the editor that matches it, without
                // the saved view. The default configuration may never have been written, and then there is nothing to open.
                bool cleanup = saved.Editor.Equals("cleanup", StringComparison.OrdinalIgnoreCase);
                if (cleanup && !File.Exists(saved.Path)) continue;
                int count = _tabs.Count;
                if (!Open(saved.Path, cleanup ? null : saved.Editor, select: false, existingOnly: true) || _tabs.Count == count)
                { skipped++; continue; }
                Tab tab = _tabs[^1];
                tab.WorkspaceId = saved.Id;
                docs.Add(saved.Id, tab);
                tab.SavedView = cleanup ? null : saved.State;
                if (tab.SavedView != null && tab.Session is IEditorViewState view) view.RestoreViewState(tab.SavedView);
            }
            if (state.Active != null && browsers.TryGetValue(state.Active, out var activeBrowser)) ShowBrowser(activeBrowser);
            else if (state.Active != null && docs.TryGetValue(state.Active, out var activeDoc)) Select(activeDoc);
            else if (docs.Values.FirstOrDefault() is { } survivor) Select(survivor);
            else ShowBrowser(_browser);
            if (skipped > 0) ShowInfo(skipped == 1 ? "Could not restore one workspace item." : $"Could not restore {skipped} workspace items.");
        }
        finally { _restoringSession = false; }
    }
}
