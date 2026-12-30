using System.Diagnostics;
using Cleanup.Core.Config;
using Cleanup.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Smgr;

/// <summary>
/// The window of smgr: the tabs that are always there (<see cref="FixedTab.All"/>), then the log tabs in the order opened. The tabs are made when
/// one is first opened, so that what a caller sets on a new window is in place for them.
/// </summary>
public sealed partial class SmgrWindow : Window, IEditorHost
{
    private const string AppTitle = "smgr";
    private const string CleanupTitle = "Clean up disk";

    private sealed class Tab(IEditorSession session)
    {
        public IEditorSession Session { get; } = session;
        // The entry of a tab that is always there, else null.
        public FixedTab? Fixed;
        public View? Focus;

        // The cleanup's path is that of its configuration, which is not what the tab is about.
        public string Label => Session is CleanupSession ? CleanupTitle : Session.Path;
    }

    private readonly List<Tab> _tabs = [];
    private readonly TabBar _bar = new() { Y = 0, Width = Dim.Fill(), Height = 1 };
    private readonly TabRule _rule = new() { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 };
    private readonly View _area = new() { X = 0, Y = 2, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true };
    private readonly DropDownTitle _menu = new() { X = 0, Y = 0 };
    private readonly HintsLine _overlay = new() { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1, Visible = false };
    private Action? _cancelClose;
    private Tab? _active;
    private bool _closing;
    // Set while a program has the terminal.
    private bool _running;

    public new IApplication App { get; }
    internal IReadOnlyList<IEditorSession> Sessions => _tabs.Select(t => t.Session).ToArray();
    internal IEditorSession? Active => _active?.Session;

    /// <summary>Runs a program in the terminal for the tab of a view, and gives its exit code, or null when it was not run.</summary>
    internal Func<ProcessStartInfo, View, int?>? Authenticate { get; set; }

    /// <summary>Releases the terminal for a program in place of the application. Replaced by tests.</summary>
    internal Func<IDisposable>? ReleaseTerminal { get; set; }

    /// <summary>Receives the error of a program that could not be run, in place of the error box. Replaced by tests.</summary>
    internal Action<string>? ReportError { get; set; }

    /// <param name="settingsPath">The settings file, or null for none: the choices then last until the window is closed.</param>
    internal SmgrWindow(IApplication app, string? settingsPath)
    {
        App = app;
        _settings = SmgrSettings.Load(settingsPath);
        DefaultCleanupConfig = Path.GetDirectoryName(settingsPath) is { Length: > 0 } folder ? Path.Combine(folder, CleanupConfig.FileName) : null;
        Authenticate = RunInTerminal;
        X = 0;
        Y = 0;
        Width = Dim.Fill();
        Height = Dim.Fill();

        // No frame, as the other apps' windows: the screen is the tab row, the rule under it and the tab. The title is still set (see Refresh), and the border
        // view emits it as the terminal title.
        BorderStyle = LineStyle.None;
        Title = AppTitle;
        _menu.Show(AppTitle, false);
        _menu.Clicked += Menu;
        _bar.X = Pos.Right(_menu);
        _bar.TabSelected += index => Select(_tabs[index]);
        _bar.TabCloseRequested += index => Close(_tabs[index].Session);
        _bar.TabContextRequested += range => Context(_tabs[range.Tab], range);
        Add(_area, _overlay, _rule, _bar, _menu);
        App.Keyboard.KeyDown += GlobalKey;
    }

    private void GlobalKey(object? sender, Key key)
    {
        if (App.TopRunnableView != this || App.Popovers?.GetActivePopover() is { Visible: true } || key.Handled) return;
        if (_closing) { if (key == Key.Esc) _cancelClose?.Invoke(); key.Handled = true; return; }
        if (key == Key.Q.WithCtrl) Quit();
        else if (key == Key.F4.WithCtrl) CloseCurrent();
        else if (key == Key.PageUp.WithCtrl) Shift(-1);
        else if (key == Key.PageDown.WithCtrl) Shift(1);
        else if (key == Key.T.WithAlt) Menu();
        else if (key == Key.S.WithCtrl && _active?.Session is CleanupSession cleanup) Save(cleanup);
        else return;
        key.Handled = true;
    }

    // Makes the tabs that are always there, one of them with what the command line gave for it.
    private void Start(FixedTab? given = null, string? argument = null)
    {
        if (_tabs.Count > 0) return;
        foreach (FixedTab entry in FixedTab.All)
            if (entry.Create(this, entry == given ? argument : null) is { } session) Add(session).Fixed = entry;
        Refresh();
    }

    // Shows a tab that is always there. A window that cannot have it shows the first.
    internal void Open(FixedTab entry, string? argument = null)
    {
        if (_closing) return;
        Start(entry, argument);
        Select(_tabs.FirstOrDefault(t => t.Fixed == entry) ?? _tabs[0]);
    }

    // Adds a tab, hidden.
    private Tab Add(IEditorSession session)
    {
        var tab = new Tab(session);
        View view = session.View;
        view.Width = Dim.Fill();
        view.Height = Dim.Fill();
        view.Visible = false;

        // The tab's dialogs are hosted in it, so the other tabs stay switchable while one is open.
        DialogScope.Mark(view);
        _tabs.Add(tab);
        _area.Add(view);
        session.Changed += Refresh;
        return tab;
    }

    // Shows a tab, leaving the shown one first and restoring its focus.
    private bool Select(Tab tab)
    {
        if (_closing) return false;
        if (_active == tab)
        {
            tab.Session.View.SetFocus();
            return true;
        }

        if (_active != null && !_active.Session.PrepareToLeave()) return false;
        HideActive();
        _active = tab;
        tab.Session.View.Visible = true;
        tab.Session.Activate();
        if (tab.Focus?.SetFocus() != true) tab.Session.View.SetFocus();
        Refresh();
        return true;
    }

    // Hides the shown tab, keeping its focus for when it is shown again.
    private void HideActive()
    {
        if (_active == null) return;
        _active.Focus = _active.Session.View.MostFocused;
        _active.Session.Deactivate();
        _active.Session.View.Visible = false;
        _active = null;
    }

    // Ctrl+PgUp and Ctrl+PgDn cycle through the tabs, wrapping.
    private void Shift(int delta)
    {
        if (_closing || _active == null) return;
        Select(_tabs[(_tabs.IndexOf(_active) + delta + _tabs.Count) % _tabs.Count]);
    }

    private void Refresh()
    {
        _bar.Show(_tabs.Select(t => new TabBarItem(t.Label, t.Session.IsDirty)).ToList(), _active == null ? -1 : _tabs.IndexOf(_active));
        Title = _active == null ? AppTitle : $"{_active.Label} — {AppTitle}";
    }

    // Only the log tabs can be closed.
    private static bool Closable(Tab tab) => tab.Session is JournalTab;

    private Tab[] Logs() => _tabs.Where(Closable).ToArray();

    public void Close(IEditorSession session) => CloseSet(_tabs.Where(t => t.Session == session && Closable(t)).ToArray());

    private void CloseCurrent()
    {
        if (_active != null) Close(_active.Session);
    }

    // Cancels the open dialogs of the tabs as Esc would, so their answers are settled. A callback that opens another dialog keeps its tab, which
    // is then selected so the user sees the dialog. Returns false then.
    private bool CancelDialogs(Tab[] tabs)
    {
        foreach (Tab tab in tabs)
        {
            if (DialogScope.Of(tab.Session.View)?.CancelAll() != false) continue;
            _closing = false;
            Select(tab);
            return false;
        }

        return true;
    }

    // Closes some log tabs.
    private void CloseSet(Tab[] targets)
    {
        if (_closing || targets.Length == 0) return;
        _closing = true;
        View? previousFocus = MostFocused;
        if (!CancelDialogs(targets)) return;

        int oldIndex = _active == null ? 0 : _tabs.TakeWhile(t => t != _active).Count(t => !targets.Contains(t));
        bool activeClosed = _active != null && targets.Contains(_active);
        if (activeClosed) { _active!.Session.Deactivate(); _active = null; previousFocus = null; }
        foreach (Tab tab in targets)
        {
            tab.Session.Changed -= Refresh;
            _area.Remove(tab.Session.View);
            _tabs.Remove(tab);
            tab.Session.Dispose();
        }

        _closing = false;
        previousFocus?.SetFocus();

        // The tab at the place of the closed one is shown, or the last.
        if (activeClosed) Select(_tabs[Math.Min(oldIndex, _tabs.Count - 1)]);
        Refresh();
    }

    // Saves what the shown tab has to save: the configuration that the cleanup edits, when it is open.
    private void Save(IEditorSession session)
    {
        if (!session.IsBusy) session.Save(_ => Refresh());
    }

    // Quits once nothing is in the way: the unsaved changes of each tab are settled first, then the running work of the tabs that have it is asked
    // about and ended. A step that refuses abandons the quit with the tab of the refusal selected, and the tabs asked about are released.
    public void Quit()
    {
        if (_closing) return;
        _closing = true;
        View? previousFocus = MostFocused;
        Tab[] targets = _tabs.ToArray();
        var revisions = new Dictionary<Tab, long>();

        // The tabs with running work that said yes to the quit, and are not finished or released yet.
        var asked = new List<(Tab Tab, IEditorRunningWork Work)>();
        void RestoreInput()
        {
            _cancelClose = null;
            _closing = false;
            _area.Enabled = true;
            _bar.Enabled = true;
            _menu.Enabled = true;
            _overlay.Visible = false;
            previousFocus?.SetFocus();
            Refresh();

            // Last: a released tab goes on with what it held, which may open a dialog.
            var pending = asked.ToArray();
            asked.Clear();
            foreach ((_, IEditorRunningWork work) in pending) work.CancelClose();
        }
        void Abort(Tab? tab)
        {
            RestoreInput();
            if (tab != null) Select(tab);
        }
        int generation = 0;
        _cancelClose = () => { generation++; Abort(null); };

        // The open dialogs are cancelled first, as Esc would, so their answers are settled before the tabs are asked about. A callback that opens
        // another dialog keeps its tab, which is then selected so the user sees the dialog.
        foreach (Tab t in targets)
        {
            if (DialogScope.Of(t.Session.View)?.CancelAll() == false) { Abort(t); return; }
        }
        foreach (Tab t in targets)
        {
            if (!t.Session.PrepareToLeave()) { Abort(t); return; }
        }
        _area.Enabled = false;
        _bar.Enabled = false;
        _menu.Enabled = false;

        void Finish()
        {
            Tab? changed = targets.FirstOrDefault(t => t.Session.IsBusy || t.Session.Revision != revisions[t]);
            if (changed != null) { Abort(changed); return; }

            // The running work is asked about first, before anything is stopped, so that a refusal of any tab stops nothing.
            foreach (Tab t in targets)
            {
                if (t.Session is not IEditorRunningWork work) continue;
                if (!work.AskToClose("Quit")) { Abort(t); return; }
                asked.Add((t, work));
            }

            // Each tab finishes its running work in turn. One that keeps its tab stops the quit, and the tabs not finished yet are released.
            while (asked.Count > 0)
            {
                (Tab tab, IEditorRunningWork work) = asked[0];
                asked.RemoveAt(0);
                if (!work.FinishClose()) { Abort(tab); return; }
            }

            RestoreInput();
            App.RequestStop(this);
        }

        void Next(int index)
        {
            if (index == targets.Length) { Finish(); return; }
            Tab tab = targets[index];
            if (tab.Session.IsDirty)
            {
                int? decision = ClosePrompt != null
                    ? ClosePrompt(tab.Session)
                    : Confirm.Choose(App, "Close document", Confirm.FileQuestion(tab.Session.SavePath, "Save changes?", tab.Session.LossWarning ?? "Discard removes your unsaved edits."), "_Save", "_Discard", "_Cancel");
                if (decision is null or 2) { Abort(tab); return; }
                if (decision == 0)
                {
                    int saving = generation;
                    long beforeSave = tab.Session.Revision;
                    _overlay.Show($"Saving {tab.Session.Path} — Esc cancels close", message: true);
                    _overlay.Visible = true;
                    tab.Session.Save(ok =>
                    {
                        if (saving != generation || !_closing) return;
                        if (!ok || tab.Session.Revision != beforeSave || tab.Session.IsDirty)
                        {
                            Abort(tab);
                            return;
                        }
                        revisions[tab] = tab.Session.Revision;
                        Next(index + 1);
                    });
                    return;
                }
            }
            revisions[tab] = tab.Session.Revision;
            Next(index + 1);
        }
        Next(0);
    }

    // smgr has no browser, no files to navigate to and no history.
    void IEditorHost.Browse() { }
    void IEditorHost.Navigate(string path, string? fragment) { }
    void IEditorHost.History(bool forward) { }

    // The dropdown under the title: the tabs (the one shown marked with a dot), then the tab commands and Quit. Focus goes to the tab first, so a
    // cancel leaves it there.
    private void Menu()
    {
        if (_closing) return;
        _active?.Session.View.SetFocus();
        Tab? active = _active;
        var tabs = _tabs.Select(t => new PaletteCommand($"{(t == active ? "●" : " ")} {t.Label}", () => Select(t))).ToList();
        var tabCommands = new List<PaletteCommand>
        {
            new("Previous tab", () => Shift(-1), "^PgUp"),
            new("Next tab", () => Shift(1), "^PgDn"),
        };
        if (active != null && Closable(active)) tabCommands.Add(new PaletteCommand("Close", () => Close(active.Session), "^F4"));
        if (Logs().Length > 0) tabCommands.Add(new PaletteCommand("Close all logs", () => CloseSet(Logs())));
        var quit = new List<PaletteCommand> { new("Quit", Quit, "^Q") };
        var anchor = _menu.ViewportToScreen(new System.Drawing.Point(0, _menu.Viewport.Height - 1));
        CommandPalette.ShowContext(App, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), tabs, tabCommands, quit);
    }

    // The right-click menu of a log tab's header.
    private void Context(Tab tab, TabBarRange range)
    {
        if (_closing || !Closable(tab)) return;
        var anchor = new System.Drawing.Rectangle(_bar.ViewportToScreen(new System.Drawing.Point(range.Start, 0)), new System.Drawing.Size(range.End - range.Start, 1));
        CommandPalette.ShowContext(App, anchor,
            [
                new PaletteCommand("Close", () => Close(tab.Session)),
                new PaletteCommand("Close others", () => CloseSet(Logs().Where(t => t != tab).ToArray())),
                new PaletteCommand("Close all logs", () => CloseSet(Logs())),
            ]);
    }

    // Sudo owns the terminal for the prompt. Never pass the command through the shell.
    private int? RunInTerminal(ProcessStartInfo start, View from)
    {
        if (_running || _active is not { } active || active.Session.View != from) return null;
        View? focus = App.TopRunnableView?.MostFocused;
        _running = true;
        try
        {
            active.Session.Deactivate();
            return ForegroundProgram.Run(App, start, ReleaseTerminal, returnTo: null, message =>
            {
                if (ReportError != null) ReportError(message);
                else Confirm.Error(App, from, "Terminal", message);
            });
        }
        finally
        {
            _active?.Session.Activate();
            focus?.SetFocus();
            _running = false;
        }
    }

    protected override bool OnKeyDown(Key key)
    {
        // Esc belongs to the tab; an unhandled Esc must not trigger the framework quit binding.
        return key == Key.Esc || base.OnKeyDown(key);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // The open dialogs of the tabs are cancelled before their views go, so no deferred teardown runs on a disposed view.
            foreach (Tab tab in _tabs) DialogScope.Of(tab.Session.View)?.CancelAll();
            App.Keyboard.KeyDown -= GlobalKey;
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
