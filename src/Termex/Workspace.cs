using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>Owns document sessions and routes workspace actions on the UI thread.</summary>
public sealed class Workspace : Window, IEditorHost
{
    /// <summary>The title of the workspace with no document open, and of the directory browser, which has no frame to show it in: the terminal title is then the application's name.</summary>
    private const string AppTitle = "termex";

    private sealed class Tab(IEditorSession session, IEditorFactory factory, string key)
    {
        public IEditorSession Session = session;
        public IEditorFactory Factory = factory;
        public string Key = key;
        public View? Focus;
    }
    private readonly List<Tab> _tabs = [];
    private readonly IReadOnlyList<IEditorFactory> _factories;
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
    private Tab? _active;
    private bool _closing;
    private readonly FileBrowser _browser;
    private readonly string _launchDirectory;
    private readonly RecentFiles? _recent;
    private bool _browserSeeded;
    private bool _browserOpen;
    private IEditorSession? _terminalResume;
    private bool _browserExit;
    private bool _browserQuit;
    private bool _openError;
    /// <summary>Receives terminal actions and their working directory.</summary>
    public Action<FileBrowserAction, string>? TerminalActionRequested { get; set; }
    public new IApplication App { get; }
    internal IReadOnlyList<IEditorSession> Sessions => _tabs.Select(t => t.Session).ToArray();
    internal IEditorSession? Active => _active?.Session;
    internal Func<IEditorSession, int?>? ClosePrompt { get; set; }
    internal Action<string>? ReportError { get; set; }

    public Workspace(IApplication app, IEnumerable<IEditorFactory> factories, string directory)
        : this(app, factories, directory, LoadRecent()) { }

    private static RecentFiles? LoadRecent()
    {
        string? path = RecentFiles.DefaultStorePathFor("termex");
        return path == null ? null : RecentFiles.Load(path);
    }

    internal Workspace(IApplication app, IEnumerable<IEditorFactory> factories, string directory, RecentFiles? recent)
    {
        App = app;
        WriteRaw = sequence => App.Driver?.WriteRaw(sequence);
        _factories = factories.ToArray();
        _launchDirectory = Path.GetFullPath(directory);
        _browser = new FileBrowser(_launchDirectory, AppTitle);
        _browser.FileOperationGuard = GuardFileOperation;
        _browser.ActionRequested = BrowserAction;
        _recent = recent;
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
        _bar.TabSelected += i => Select(_tabs[i]);
        _bar.TabContextRequested += r => Context(_tabs[r.Tab], r);

        // The overlay is added after the area, so it covers the active editor's last row while it is shown.
        Add(_area, _overlay, _rule, _bar, _menu);
        App.Keyboard.KeyDown += GlobalKey;
        App.Mouse.MouseEvent += OnMouse;
    }

    private void OnMouse(object? sender, Mouse mouse)
    {
        if (mouse.IsPressed && App.TopRunnableView == this) ClearInfo();
    }

    private void GlobalKey(object? sender, Key key)
    {
        if (App.TopRunnableView != this || App.Popovers?.GetActivePopover() is { Visible: true } || key.Handled) return;
        ClearInfo();
        if (_closing) { if (key == Key.Esc) _cancelClose?.Invoke(); key.Handled = true; return; }
        if (key == Key.O.WithCtrl) Browse();
        else if (key == Key.Q.WithCtrl) Quit();
        else if (key == Key.F4.WithCtrl && _active != null) Close(_active.Session);
        else if (key == Key.PageUp.WithCtrl) Shift(-1);
        else if (key == Key.PageDown.WithCtrl) Shift(1);
        else if (key == Key.S.WithCtrl && _active != null) Save(_active);
        else if (key == Key.F10) Menu();
        else return;
        key.Handled = true;
    }

    public bool Open(string path, string? editor = null, bool select = true)
    {
        if (_closing) return false;
        _openError = false;
        try
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full)) { Error($"Cannot open a directory as a document: {full}"); return false; }
            string key = File.Exists(full) ? PhysicalPath.ResolveExisting(full) : PhysicalPath.Resolve(full);
            string? identity = FileIdentity.TryGet(key);
            Tab? existing = _tabs.FirstOrDefault(t => PathComparer.Equals(t.Key, key) || PathComparer.Equals(t.Session.Path, full) || (identity != null && identity == FileIdentity.TryGet(t.Key)));
            if (existing != null)
            {
                if (editor != null && !string.Equals(existing.Factory.Id, editor, StringComparison.OrdinalIgnoreCase))
                    Error($"{existing.Session.Path} is already open in {existing.Factory.Name}. Close it before choosing another editor.");
                return !select || Select(existing);
            }
            var matches = editor == null ? _factories.Where(f => f.Matches(full)).ToArray() : _factories.Where(f => string.Equals(f.Id, editor, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length == 0 && editor == null) matches = _factories.Where(f => f.Id == "text").ToArray();
            if (matches.Length == 0) { Error($"No editor is available for {full}."); return false; }
            IEditorFactory factory = matches[0];
            if (matches.Length > 1)
            {
                int? choice = Confirm.Choose(App, "Open with", full, matches.Select(f => f.Name).ToArray());
                if (choice is null) return false;
                factory = matches[choice.Value];
            }
            bool create = !File.Exists(full);
            if (create && !Directory.Exists(Path.GetDirectoryName(full))) { Error($"Directory does not exist: {Path.GetDirectoryName(full)}"); return false; }
            if (select && _active != null && !_active.Session.PrepareToLeave()) return false;
            IEditorSession? session = factory.Open(this, full, create);
            if (session == null) return false;
            var tab = new Tab(session, factory, key);
            _tabs.Add(tab);
            session.Changed += Refresh;
            session.View.X = 0;
            session.View.Y = 0;
            session.View.Width = Dim.Fill();
            session.View.Height = Dim.Fill();
            session.View.Visible = false;
            _area.Add(session.View);
            if ((_active == null || select) && !Select(tab))
            {
                session.Changed -= Refresh;
                _area.Remove(session.View);
                _tabs.Remove(tab);
                session.Dispose();
                return false;
            }
            if (!_browserSeeded) { _browser.RevealOnNextShow(full); _browserSeeded = true; }
            if (!create) RecordRecent(full);
            Refresh();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { Error($"{path}: {ex.Message}"); return false; }
    }
    private static StringComparer PathComparer => PathComparison.Comparer;
    private void Error(string message) { _openError = true; if (ReportError != null) ReportError(message); else MessageBox.ErrorQuery(App, "Termex", message, "_OK"); }
    private bool Select(Tab tab)
    {
        if (_closing) return false;
        if (_active == tab)
        {
            tab.Session.View.SetFocus();
            return true;
        }
        if (_active != null && !_active.Session.PrepareToLeave()) return false;
        if (_active != null)
        {
            _active.Focus = _active.Session.View.MostFocused;
            _active.Session.Deactivate();
            _active.Session.View.Visible = false;
        }
        _active = tab;
        tab.Session.View.Visible = true;
        tab.Session.Activate();
        if (tab.Focus?.SetFocus() != true) tab.Session.View.SetFocus();
        Refresh();
        return true;
    }
    private void Shift(int delta)
    {
        if (_active == null || _tabs.Count == 0) return;
        Select(_tabs[(_tabs.IndexOf(_active) + delta + _tabs.Count) % _tabs.Count]);
    }
    private void Refresh()
    {
        var labels = _tabs.Select(t => Path.GetFileName(t.Session.Path)).ToArray();
        for (int i = 0; i < labels.Length; i++)
        {
            if (_tabs.Count(t => PathComparer.Equals(Path.GetFileName(t.Session.Path), labels[i])) < 2) continue;
            string[] parts = _tabs[i].Session.Path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (int n = 2; n <= parts.Length; n++)
            {
                string suffix = string.Join(Path.DirectorySeparatorChar, parts.TakeLast(n));
                if (_tabs.Where((_, j) => j != i).All(t => !PathComparer.Equals(string.Join(Path.DirectorySeparatorChar, t.Session.Path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).TakeLast(n)), suffix))) { labels[i] = suffix; break; }
            }
        }
        _barItems = _tabs.Select((t, i) => new TabBarItem(labels[i], t.Session.IsDirty)).ToArray();
        _bar.Show(_barItems, _active == null ? -1 : _tabs.IndexOf(_active));
        Title = _active == null ? AppTitle : $"{_active.Session.Path} — {_active.Factory.Name}";
    }
    private void Save(Tab tab)
    {
        if (tab.Session.IsBusy) return;
        tab.Session.Save(ok =>
        {
            if (ok) RecordRecent(tab.Session.Path);
            Refresh();
        });
    }

    public void Close(IEditorSession session) => CloseSet(_tabs.Where(t => t.Session == session).ToArray(), false);
    public void Quit() => CloseSet(_tabs.ToArray(), true);
    private void CloseSet(Tab[] targets, bool quit)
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
            _closing = false;
            _area.Enabled = true;
            _bar.Enabled = true;
            _menu.Enabled = true;
            ShowCloseProgress(null);
            previousFocus?.SetFocus();
            Refresh();
        }
        void Abort(Tab? tab)
        {
            RestoreInput();
            if (tab != null) Select(tab);
        }
        int generation = 0;
        _cancelClose = () => { generation++; Abort(null); };
        foreach (Tab t in targets)
        {
            if (!t.Session.PrepareToLeave()) { Abort(t); return; }
        }
        _area.Enabled = false;
        _bar.Enabled = false;
        _menu.Enabled = false;
        void Next(int index)
        {
            if (index == targets.Length)
            {
                Tab? changed = targets.FirstOrDefault(t => t.Session.IsBusy || t.Session.Revision != revisions[t]);
                if (changed != null) { Abort(changed); return; }
                int oldIndex = _active == null ? 0 : _tabs.TakeWhile(t => t != _active).Count(t => !targets.Contains(t));
                bool activeClosed = _active != null && targets.Contains(_active);
                if (activeClosed) { _active!.Session.Deactivate(); _active = null; previousFocus = null; }
                foreach (Tab t in targets)
                {
                    t.Session.Changed -= Refresh;
                    _area.Remove(t.Session.View);
                    _tabs.Remove(t);
                    t.Session.Dispose();
                }
                RestoreInput();
                PruneHistory();
                if (activeClosed && _tabs.Count > 0) Select(_tabs[Math.Min(oldIndex, _tabs.Count - 1)]);
                Refresh();
                if (quit) App.RequestStop(this); else if (_tabs.Count == 0) Browse();
                return;
            }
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
                    decision = Confirm.Choose(App, "Close document", $"{tab.Session.Path}\n{tab.Session.LossWarning}", "_Close", "_Cancel") == 0 ? 1 : 2;
                else decision = Confirm.Choose(App, "Close document", $"{tab.Session.Path}\n{tab.Session.LossWarning}\nSave changes?", "_Save", "_Discard", "_Cancel");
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
    public void Browse()
    {
        if (_closing || _browserOpen || (_active != null && !_active.Session.PrepareToLeave())) return;
        _browserOpen = true;
        _browserSeeded = true;
        _browserQuit = false;
        _browserExit = false;
        try
        {
            while (!_browserExit)
            {
                string? path = _browser.Show(App, [new AllowedTypeAny(), new AllowedType("Markdown files", [".md", ".markdown", ".mdown", ".mkd"]), new AllowedType("Delimited files", [".csv", ".tsv", ".tab"]), new AllowedType("Text files", ".txt")]);
                if (_browserExit) break;
                if (path == null)
                {
                    if (_tabs.Count == 0) App.RequestStop(this);
                    break;
                }
                if (OpenFromBrowser(path)) break;
            }
        }
        finally
        {
            _browserOpen = false;
            if (_terminalResume == _active?.Session) _terminalResume?.Activate();
            _terminalResume = null;
        }
        if (_browserQuit) Quit();
    }

    private bool OpenFromBrowser(string path, string? editor = null)
    {
        if (Open(path, editor)) return true;
        if (_openError && editor == null && File.Exists(path) && Confirm.Choose(App, "Open file", $"Could not open {path}. Choose another editor?", "Open _with", "_Cancel") == 0)
            return OpenWith(path);
        return false;
    }

    private bool OpenWith(string path)
    {
        if (Directory.Exists(path) || _factories.Count == 0) return false;
        int? choice = Confirm.Choose(App, "Open with", path, _factories.Select(f => f.Name).ToArray());
        return choice is int i && Open(path, _factories[i].Id);
    }

    private void BrowserAction(FileBrowserAction action, OpenDialog dialog)
    {
        switch (action)
        {
            case FileBrowserAction.OpenWith:
                if (dialog.BrowserSelectedPath is { } selected && OpenWith(selected)) { _browserExit = true; App.RequestStop(dialog); }
                break;
            case FileBrowserAction.NewFile:
                string? name = AskFileName();
                if (!string.IsNullOrWhiteSpace(name) && dialog.BrowserDirectory is { } directory)
                {
                    if (Path.GetFileName(name) != name || name is "." or "..") Error("Enter a file name in the current directory.");
                    else if (OpenFromBrowser(Path.Combine(directory, name))) { _browserExit = true; App.RequestStop(dialog); }
                }
                break;
            case FileBrowserAction.RevealActiveFile:
                if (_active != null) dialog.RevealBrowserFile(_active.Session.Path);
                break;
            case FileBrowserAction.Recent:
                if (ShowRecent() || _browserQuit) { _browserExit = true; App.RequestStop(dialog); }
                break;
            case FileBrowserAction.OpenShell:
            case FileBrowserAction.RunCommand:
                if (dialog.BrowserDirectory is { } cwd) { RunTerminalAction(action, cwd); dialog.RefreshBrowser(); }
                break;
            case FileBrowserAction.Quit:
                _browserQuit = true; _browserExit = true; App.RequestStop(dialog);
                break;
        }
    }

    private void RecordRecent(string path) { _recent?.Add(path); _recent?.TrySave(); }
    private bool ShowRecent()
    {
        using var picker = new RecentPicker<string>(App, _recent,
            path => !File.Exists(path) ? (null, $"File no longer exists: {path}") : OpenFromBrowser(path) ? (path, null) : (null, null),
            "Recent files", KeyHints.Plain("Enter Open  Del Remove  Esc Back  ^Q Quit"), false, itemsName: "files", errorTitle: "Open file");
        App.Run(picker);
        if (picker.QuitRequested) { if (_browserOpen) { _browserQuit = true; _browserExit = true; } else Quit(); }
        return picker.Opened != null;
    }
    private void RunTerminalAction(FileBrowserAction action, string directory)
    {
        if (TerminalActionRequested != null) TerminalActionRequested(action, directory);
        else Error("Terminal actions are unavailable in this session.");
    }
    internal void ResumeAfterTerminal(IEditorSession session)
    {
        if (_browserOpen) _terminalResume = session;
        else if (_active?.Session == session) session.Activate();
    }
    private void RevealActive()
    {
        if (_active == null) return;
        _browser.RevealOnNextShow(_active.Session.Path);
        Browse();
    }
    internal string? GuardFileOperation(string operation, string path)
    {
        try
        {
            string candidate = PhysicalPath.Resolve(path);
            string prefix = Path.TrimEndingDirectorySeparator(candidate) + Path.DirectorySeparatorChar;
            string? identity = FileIdentity.TryGet(candidate);
            foreach (Tab tab in _tabs)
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
    private string? AskFileName()
    {
        using var dialog = new Dialog<bool> { Title = "New file", Width = 50, Height = 6 };
        var field = new TextField { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        var cancel = new Button { Text = "_Cancel" };
        var ok = new Button { Text = "_Create", IsDefault = true };
        cancel.Accepting += (_, e) => { e.Handled = true; App.RequestStop(dialog); };
        ok.Accepting += (_, e) => { e.Handled = true; dialog.Result = true; App.RequestStop(dialog); };
        dialog.Add(field); dialog.AddButton(cancel); dialog.AddButton(ok); field.SetFocus();
        App.Run(dialog);
        return dialog.Result == true ? field.Text : null;
    }
    public void Navigate(string path, string? fragment)
    {
        var previous = Capture();
        if (!Open(path)) return;
        if (fragment != null && _active?.Session is IEditorNavigation destination) destination.GoToFragment(fragment);
        if (previous != null) { _back.Push(previous.Value); _forward.Clear(); }
    }
    private (IEditorSession Session, Action Position)? Capture() =>
        _active?.Session is IEditorNavigation nav ? (_active.Session, nav.CapturePosition()) : null;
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
            item.Position();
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
    // The dropdown under the title, as dbx's connection menu (ShowConnectionMenu): the open tabs first (the active one marked with a dot), then the
    // file and browse commands, the tab commands, the terminal actions and Quit. Focus goes to the editor first, so a cancel leaves it there.
    private void Menu()
    {
        if (_closing) return;
        _active?.Session.View.SetFocus();
        string HereDirectory() => Path.GetDirectoryName(_active?.Session.Path) ?? _launchDirectory;
        PaletteCommand[] tabs = [.. _tabs.Select(t => new PaletteCommand($"{(t == _active ? "●" : " ")} {t.Session.Path}", () => Select(t)))];
        PaletteCommand[] files =
        [
            new("Browse", Browse, "^O"),
            new("Reveal active file", RevealActive),
            new("Recent files", () => ShowRecent()),
        ];
        PaletteCommand[] tabCommands =
        [
            new("Previous tab", () => Shift(-1), "^PgUp"),
            new("Next tab", () => Shift(1), "^PgDn"),
            new("Save", () => { if (_active != null) Save(_active); }, "^S"),
            new("Close", () => { if (_active != null) Close(_active.Session); }, "^F4"),
            new("Close others", () => CloseSet(_tabs.Where(t => t != _active).ToArray(), false)),
            new("Close all", () => CloseSet(_tabs.ToArray(), false)),
            new("Copy file path…", ShowFilePathMenu, FilePathKeyText),
        ];
        PaletteCommand[] terminal =
        [
            new("Open shell here", () => RunTerminalAction(FileBrowserAction.OpenShell, HereDirectory())),
            new("Run command…", () => RunTerminalAction(FileBrowserAction.RunCommand, HereDirectory())),
        ];
        PaletteCommand[] quit = [new("Quit", Quit, "^Q")];
        var anchor = _menu.ViewportToScreen(new System.Drawing.Point(0, _menu.Viewport.Height - 1));
        CommandPalette.ShowContext(App, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)),
            tabs.Length == 0 ? [files, tabCommands, terminal, quit] : [tabs, files, tabCommands, terminal, quit]);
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
                new PaletteCommand("Close others", () => CloseSet(_tabs.Where(t => t != tab).ToArray(), false)),
                new PaletteCommand("Close all", () => CloseSet(_tabs.ToArray(), false)),
            ]);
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
        FilePathMenu.Commands(App, tab.Session.Path, sequence => WriteRaw(sequence), (text, _) => ShowInfo(text));

    // Shift+F1 and the dropdown's Copy file path…: the file path items alone, under the active tab's header. The editors do not handle the key
    // while they are hosted, so it reaches the workspace.
    private void ShowFilePathMenu()
    {
        if (_closing || _active == null) return;
        int index = _tabs.IndexOf(_active);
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

    private void ShowInfo(string text)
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
        // Esc belongs to the editor; an unhandled Esc must not trigger the framework quit binding.
        return key == Key.Esc || base.OnKeyDown(key);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            App.Keyboard.KeyDown -= GlobalKey;
            App.Mouse.MouseEvent -= OnMouse;
            foreach (Tab tab in _tabs.ToArray())
            {
                tab.Session.Changed -= Refresh;
                _area.Remove(tab.Session.View);
                tab.Session.Dispose();
            }
            _tabs.Clear();
        }
        base.Dispose(disposing);
    }
}
