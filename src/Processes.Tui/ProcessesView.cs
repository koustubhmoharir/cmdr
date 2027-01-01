using Processes.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Processes.Tui;

public sealed partial class ProcessesView : View
{
    /// <summary>The start of the message that the shown list is not the current one. The next good read clears it.</summary>
    public const string StaleStatus = "Process list stale";

    private static readonly TimeSpan Still = TimeSpan.FromSeconds(3);

    private readonly IApplication _app;
    private readonly TimeProvider _clock;
    private readonly ProcessTracker _tracker = new();
    // The lines that are not as they are by default, see ProcessList.ExpandedByDefault.
    private readonly HashSet<ProcessKey> _toggledTree = [];
    private readonly HashSet<ProcessKey> _toggledApps = [];
    // The rows of this system, and all rows: those of the distros follow them.
    private IReadOnlyList<ProcessRow> _own = [];
    private IReadOnlyList<ProcessRow> _rows = [];
    private IReadOnlyList<ProcessLine> _lines = [];
    private ProcessSnapshot? _snapshot;
    private ProcessView _view = ProcessView.Apps;
    private ProcessSort _sort = ProcessSort.Cpu;
    private bool _descending = true;
    private int _index, _top;
    private bool _followSelection = true;
    private int _processes, _apps;
    private string _status = "";
    private bool _error, _sortAnew;
    private long? _inputAt;

    // The line the cursor follows. Null until the user moves it, so that it stays at the top while the first reads reorder the list.
    private (ProcessKey Key, bool IsApp)? _cursor;

    // The processes are those of Windows, which has other names and figures for some things.
    private readonly bool _windows;

    public ProcessesView(IApplication app, TimeProvider? clock = null, bool windows = false)
    {
        _app = app;
        _windows = windows;
        _clock = clock ?? TimeProvider.System;
        CanFocus = true;
        _findRow = CreateFindRow();
        Add(_hints, _message, _findRow);
        UpdateBars();
    }

    public event Action? RefreshRequested;
    public event Action<ProcessRow>? DetailsRequested;

    /// <summary>Asks the host to open the folder of a program.</summary>
    public event Action<string>? FolderRequested;
    public event Action? SystemDetailsRequested;

    /// <summary>Commands of the host for the whole list, for the palette.</summary>
    public Func<IEnumerable<PaletteCommand>>? HostCommands { get; set; }

    public ProcessRow? Selected => SelectedLine?.Process;
    internal ProcessLine? SelectedLine => _index >= 0 && _index < _lines.Count ? _lines[_index] : null;
    internal IReadOnlyList<ProcessLine> Lines => _lines;
    internal ProcessView ShownView => _view;
    internal (ProcessSort Column, bool Descending) SortOrder => (_sort, _descending);

    /// <summary>Shows a new read of this system, beside the distros as they are now.</summary>
    /// <param name="distros">The running WSL distros, or null where there is no WSL to show.</param>
    public void Update(ProcessSnapshot snapshot, IReadOnlyList<WslDistro>? distros = null)
    {
        _snapshot = snapshot;
        _distros = distros;
        _own = _tracker.Update(snapshot);

        _updated = $"Updated {_clock.GetLocalNow():HH:mm:ss}";
        if (_status.StartsWith(StaleStatus, StringComparison.Ordinal))
        {
            _status = "";
            _error = false;
        }

        bool keep = !_sortAnew && Held;
        _sortAnew = false;
        Show(keep);
    }

    private void Show(bool keep)
    {
        Combine();
        var live = _rows.Where(row => !row.Ended).ToList();
        _processes = live.Count;
        _apps = CountApps(live);
        _present = Present(_rows);

        // A line of a distro stays as it is while the distro is listed, and so do its processes while they are not read.
        var keys = _rows.Select(row => row.Key).ToHashSet();
        bool Gone(ProcessKey key) => !keys.Contains(key) && !Waiting(key) && !(key.Pid < 0 && Distro(key.System) is not null);
        _toggledTree.RemoveWhere(Gone);
        _toggledApps.RemoveWhere(Gone);
        DropEndedMarks();

        int top = _top;
        Rebuild(keep);
        // The list does not scroll after a process that a new order moves out of sight: what is looked at stays, such as the top of the list.
        _followSelection = _index >= top && _index < top + Math.Max(1, VisibleRows);
        _top = top;
        FitViewport();
    }

    public void Status(string message, bool error = false)
    {
        _status = message;
        _error = error;
        UpdateBars();
    }

    /// <summary>The text of the details of a process from the last read, or null when it has ended.</summary>
    /// <param name="info">What to show in place of the process as the list has it, when more was read about it.</param>
    public StyledText? DetailsText(ProcessKey key, ProcessDetails details, ProcessInfo? info = null)
    {
        if (Find(key) is not { Ended: false } row) return null;
        var tracker = key.System.Length == 0 ? _tracker : _trackers.GetValueOrDefault(key.System);
        StyledText text = ProcessDetailsText.Build(info is null ? row : row with { Info = info }, _rows, details, tracker?.History(key) ?? [],
            _clock.GetUtcNow(), _clock.LocalTimeZone, _windows && key.System.Length == 0);
        return key == VirtualMachine ? new StyledTextBuilder().Add(text).Add(DistroLines()).Build() : text;
    }

    /// <summary>The text of the details of the system from the last read, or null before the first.</summary>
    public StyledText? SystemDetails() => _snapshot is { } snapshot ? SystemDetailsText.Build(snapshot, _own, _windows) : null;

    private ProcessRow? Find(ProcessKey key) => _rows.FirstOrDefault(row => row.Key == key);

    // The order stays while the user is at work in the list, or looks at a menu or a dialog over it.
    private bool Held => Covered || (_inputAt is { } at && _clock.GetElapsedTime(at) < Still);

    private bool Covered
    {
        get
        {
            if (DialogScope.Of(this)?.HasOpenDialog == true) return true;
            if (_app.TopRunnableView is not { } top) return false;
            for (View? view = this; view is not null; view = view.SuperView)
                if (view == top) return false;
            return true;
        }
    }

    // The user is at work in the list. What was said about the work before is read by now, but a stale list stays stale.
    private void Touch()
    {
        _inputAt = _clock.GetTimestamp();
        if (_status.Length > 0 && !_status.StartsWith(StaleStatus, StringComparison.Ordinal)) Status("");
    }

    private ProcessListOptions Options(ProcessView view, string filter, IReadOnlySet<ProcessKey> toggled, IReadOnlyList<ProcessLine>? keep) =>
        new(view, _sort, _descending, filter, toggled, keep) { Distros = _distros };

    private HashSet<ProcessKey> Toggled => _view == ProcessView.Apps ? _toggledApps : _toggledTree;

    private bool Filtered => !string.IsNullOrWhiteSpace(Filter);

    private void Redraw()
    {
        UpdateBars();
        SetNeedsDraw();
    }

    private void Rebuild(bool keep, bool toFirst = false)
    {
        _lines = ProcessList.Build(_rows, Options(_view, Filter, Toggled, keep ? _lines : null));
        if (toFirst)
        {
            _index = _top = 0;
            _followSelection = true;
            if (_lines.Count > 0) _cursor = LineId(_lines[0]);
        }
        else if (_cursor is { } cursor)
        {
            int found = IndexOf(line => LineId(line) == cursor);
            if (found < 0) found = IndexOf(line => line.Process.Key == cursor.Key);
            if (found < 0 && Waiting(cursor.Key))
            {
                // The process can come back with the next read of its distro, so the cursor waits for it on the distro's line.
                int distro = IndexOf(line => line.Process.Key == ProcessList.DistroKey(cursor.Key.System));
                _index = distro >= 0 ? distro : Math.Clamp(_index, 0, Math.Max(0, _lines.Count - 1));
            }
            else
            {
                _index = found >= 0 ? found : Math.Clamp(_index, 0, Math.Max(0, _lines.Count - 1));
                if (_lines.Count > 0) _cursor = LineId(_lines[_index]);
            }
        }
        else _index = 0;

        FitViewport();
        Redraw();
    }

    private static (ProcessKey, bool) LineId(ProcessLine line) => (line.Process.Key, line.IsApp);

    private int IndexOf(Func<ProcessLine, bool> match)
    {
        for (int i = 0; i < _lines.Count; i++)
            if (match(_lines[i])) return i;
        return -1;
    }

    private void MoveTo(int index)
    {
        _index = Math.Clamp(index, 0, Math.Max(0, _lines.Count - 1));
        if (SelectedLine is { } line) _cursor = LineId(line);
        EnsureVisible();
        Redraw();
    }

    // The list of the view with everything expanded, to know what stands above a process.
    private IReadOnlyList<ProcessLine> FullList()
    {
        // All apps are collapsed by default, and in the tree only WSL.
        var toggled = _view == ProcessView.Apps ? _rows.Select(row => row.Key).ToHashSet()
            : VirtualMachine is { } machine ? [machine] : new HashSet<ProcessKey>();
        return ProcessList.Build(_rows, Options(_view, "", toggled, null));
    }

    // The lines above a process, the nearest first.
    private static IEnumerable<ProcessLine> Ancestors(IReadOnlyList<ProcessLine> lines, ProcessKey key)
    {
        int at = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Process.Key != key) continue;
            at = i;
            if (!lines[i].IsApp) break;
        }

        if (at < 0) yield break;
        int depth = lines[at].Depth;
        for (int i = at - 1; i >= 0 && depth > 0; i--)
        {
            if (lines[i].Depth >= depth) continue;
            depth = lines[i].Depth;
            yield return lines[i];
        }
    }

    // Expands what hides the process.
    private void Reveal(ProcessKey key)
    {
        if (_view == ProcessView.Flat || ProcessList.Build(_rows, Options(_view, "", Toggled, null)).Any(line => line.Process.Key == key)) return;
        foreach (var line in Ancestors(FullList(), key))
            SetExpanded(line, true);
    }

    private bool IsExpanded(ProcessLine line) =>
        ProcessList.ExpandedByDefault(_view, line.Kind) != Toggled.Contains(line.Process.Key);

    private void SetExpanded(ProcessLine line, bool expanded)
    {
        if (expanded == ProcessList.ExpandedByDefault(_view, line.Kind)) Toggled.Remove(line.Process.Key);
        else Toggled.Add(line.Process.Key);
    }

    private void Toggle(ProcessLine line)
    {
        if (line.Expanded is not { } expanded) return;
        SetExpanded(line, !expanded);
        Rebuild(keep: true);
        EnsureVisible();
    }

    private void ToggleAll()
    {
        if (_view == ProcessView.Flat || Filtered) return;
        var full = FullList();
        var expandable = full.Where(line => line.Expanded is not null).ToList();
        if (expandable.Count == 0) return;
        // A cursor that waits for a distro is from now on where it is shown, as what is shown is what the key is meant for.
        if (_cursor is { } waits && Waiting(waits.Key) && SelectedLine is { } shown) _cursor = LineId(shown);
        // What is below a collapsed WSL is not seen, so it does not tell whether all is collapsed.
        bool hidden = false, open = true;
        foreach (var line in full)
        {
            bool below = hidden && line.Depth > 0;
            if (line.Depth == 0) hidden = line.Kind == LineKind.Wsl && !IsExpanded(line);
            if (!below && line.Expanded is not null && IsExpanded(line)) open = false;
        }
        // A process that is hidden leaves the cursor on the line that stands for it.
        if (!open && _cursor is { } cursor && Ancestors(full, cursor.Key).LastOrDefault() is { } top) _cursor = LineId(top);
        foreach (var line in expandable) SetExpanded(line, open);
        Rebuild(keep: true);
        EnsureVisible();
    }

    internal void Sort(ProcessSort column)
    {
        if (_sort == column) _descending = !_descending;
        else
        {
            _sort = column;
            _descending = ProcessColumns.DescendingFirst(column);
        }

        Rebuild(keep: false);
    }

    internal void SetView(ProcessView view)
    {
        if (_view == view) return;
        _view = view;
        Rebuild(keep: false);
    }

    private int HeadingRow => FindVisible ? 2 : 1;
    private int FirstRow => HeadingRow + 1;
    private int VisibleRows => Math.Max(0, Viewport.Height - FirstRow - 2);

    private void EnsureVisible()
    {
        _followSelection = true;
        FitViewport();
    }

    // Redraws and periodic reads must allow a wheel-scrolled selection to stay off screen.
    private void FitViewport()
    {
        int height = Math.Max(1, VisibleRows);
        // Until the user moves the cursor it is at the top, and the list shows the top.
        if (_followSelection) _top = Math.Clamp(_top, _index - height + 1, _index);
        _top = ListScroll.ClampOffset(_top, _lines.Count, height);
    }

    private void Refresh()
    {
        _sortAnew = true;
        Rebuild(keep: false);
        RefreshRequested?.Invoke();
    }

    private void RequestDetails()
    {
        if (SelectedLine is not { } line) return;
        if (line.Kind is LineKind.Distro or LineKind.Cache) RequestFigures(line);
        else DetailsRequested?.Invoke(line.Process);
    }

    internal bool HandleKey(Key key)
    {
        Touch();
        if (Filtering) return HandleFindKey(key);
        if (key == Key.F.WithCtrl) { OpenFind(); return true; }
        if (FindVisible)
        {
            if (key == Key.Esc) { CloseFind(); return true; }
            if ((key == Key.CursorUp && _index == 0) || key == Key.Tab || key == Key.Tab.WithShift)
            {
                ListFindRow.ResumeEditing(FindBox);
                Redraw();
                return true;
            }
        }

        // A find is closed first, and a second Esc clears the marks.
        if (key == Key.Esc && _marked.Count > 0) { ClearMarks(); return true; }
        if (HandleCommandKey(key)) return true;
        if (key == Key.Enter) { RequestDetails(); return true; }
        // Space is for marks, and must not start a find.
        if (key == Key.Space) { ToggleMark(); return true; }
        // Before typing: an open find takes the other keys that delete.
        if (key == Key.Delete || key == Key.Delete.WithShift)
        {
            RequestEnd(Selected?.Key, force: key != Key.Delete);
            return true;
        }

        if (key == Key.CursorUp) MoveTo(_index - 1);
        else if (key == Key.CursorDown) MoveTo(_index + 1);
        else if (key == Key.PageUp) MoveTo(_index - Math.Max(1, VisibleRows));
        else if (key == Key.PageDown) MoveTo(_index + Math.Max(1, VisibleRows));
        else if (key == Key.Home) MoveTo(0);
        else if (key == Key.End) MoveTo(_lines.Count - 1);
        else if (key == Key.CursorLeft) Left();
        else if (key == Key.CursorRight) Right();
        else return Type(key);
        return true;
    }

    // The keys that mean the same in the list and in the field of Find.
    private bool HandleCommandKey(Key key)
    {
        if (key == Key.S.WithAlt) { ShowSortMenu(); return true; }
        if (key == Key.V.WithAlt) { ShowViewMenu(); return true; }
        if (key == Key.D0.WithAlt) { ToggleAll(); return true; }
        if (key == Key.F5) { Refresh(); return true; }
        if (key == Key.F10)
        {
            if (SelectedLine is null) return true;
            EnsureVisible();
            SetNeedsDraw();
            var anchor = ViewportToScreen(new System.Drawing.Point(2, _index - _top + FirstRow));
            ShowItemMenu(anchor);
            return true;
        }

        if (key != CommandPalette.OpenKey) return false;
        CommandPalette.Show(_app, Commands());
        return true;
    }

    private void Left()
    {
        if (SelectedLine is not { } line) return;
        if (line.Expanded == true) { MoveTo(_index); Toggle(line); return; }
        for (int i = _index - 1; i >= 0; i--)
        {
            if (_lines[i].Depth < line.Depth) { MoveTo(i); return; }
        }
    }

    private void Right()
    {
        if (SelectedLine is not { } line) return;
        if (line.Expanded == false) { MoveTo(_index); Toggle(line); }
        else if (line.Expanded == true && _index + 1 < _lines.Count && _lines[_index + 1].Depth > line.Depth) MoveTo(_index + 1);
    }

    // Typing in the list starts or continues a find.
    private bool Type(Key key)
    {
        var rune = key.AsRune;
        if (!key.IsCtrl && !key.IsAlt && rune != default && !System.Text.Rune.IsControl(rune)) OpenFind();
        // An open find also takes the keys that delete.
        else if (!FindVisible) return false;
        return _findRow.EditFromList(key);
    }

    internal IReadOnlyList<PaletteCommand> ViewCommands() =>
    [
        .. Enum.GetValues<ProcessView>().Select(view => new PaletteCommand($"{(view == _view ? "●" : " ")} {view}", () => SetView(view))),
    ];

    private void ShowSortMenu() => CommandPalette.ShowContext(_app, Cell(0, HeadingRow), SortCommands());

    private void ShowViewMenu() => CommandPalette.ShowContext(_app, Cell(Math.Max(0, ViewButtonX), 0), ViewCommands());

    private System.Drawing.Rectangle Cell(int x, int y) => new(ViewportToScreen(new System.Drawing.Point(x, y)), new System.Drawing.Size(1, 1));

    private void ShowItemMenu(System.Drawing.Point screen) =>
        CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(screen, new System.Drawing.Size(1, 1)), ItemCommands());

    /// <summary>The commands of the item menu. Each acts on the process the menu was made for, as it is when the command runs.</summary>
    internal IReadOnlyList<PaletteCommand> ItemCommands()
    {
        if (SelectedLine is not { } line) return [];
        if (line.Kind is LineKind.Distro or LineKind.Cache) return GroupCommands(line);
        bool wsl = line.Kind == LineKind.Wsl;
        var key = line.Process.Key;
        var info = line.Process.Info;
        var id = LineId(line);
        var commands = new List<PaletteCommand>();

        void Add(string name, Action<ProcessRow> act, string keyText = "") => commands.Add(new(name, () =>
        {
            if (Find(key) is { Ended: false } row) act(Named(row));
            else Status($"The process {key.Pid} has ended.", true);
        }, keyText));

        Add("Details", row => DetailsRequested?.Invoke(row), "Enter");
        // The virtual machine is not ended or marked: WSL is shut down instead.
        if (!wsl)
        {
            commands.Add(new("End…", () => RequestEnd(key, force: false), "Del"));
            commands.Add(new("Force to end…", () => RequestEnd(key, force: true), "⇧Del"));
            Add("Mark", _ =>
            {
                int at = IndexOf(other => LineId(other) == id);
                if (at >= 0) { MoveTo(at); ToggleMark(); }
            }, "Space");
        }
        if (info.Arguments is not null || info.CommandLine is not null)
            Add("Copy command line", row =>
            {
                if (row.Info.CommandLine is { } command) Copy(TextWidth.Clean(command));
                else if (row.Info.Arguments is { } arguments) Copy(ProcessFormat.Command(arguments));
            });
        Add("Copy name", row => Copy(TextWidth.Clean(row.Title)));
        Add("Copy PID", row => Copy(row.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (info.Program is { } program)
        {
            Add("Copy program path", row => { if (row.Info.Program is { } path) Copy(path); });
            if (Folder(program, key.System) is not null)
            {
                Add("Open program folder", row =>
                {
                    if (row.Info.Program is not { } path || Folder(path, key.System) is not { } folder) return;
                    // Windows shows the files of a distro as a network share.
                    FolderRequested?.Invoke(key.System.Length == 0 ? folder : $@"\\wsl.localhost\{key.System}{folder.Replace('/', '\\')}");
                });
                Add("Copy program folder", row =>
                {
                    if (row.Info.Program is { } path && Folder(path, key.System) is { } folder) Copy(folder);
                });
            }
        }

        if (line.Expanded is { } expanded) commands.Add(ExpandCommand(id, expanded));
        if (wsl) commands.Add(new($"Shut down {ProcessList.WslTitle}…", () => ShutDownRequested?.Invoke(null)));
        return commands;
    }

    // The folder of a program. A path of Windows is taken apart as Windows does, on any system.
    private string? Folder(string program, string distro)
    {
        if (distro.Length > 0)
            return program.StartsWith('/') ? program[..Math.Max(1, program.LastIndexOf('/'))] : null;
        if (!_windows) return System.IO.Path.GetDirectoryName(program) is { Length: > 0 } parent ? parent : null;
        int end = program.LastIndexOfAny(['\\', '/']);
        if (end <= 0) return null;
        // The root of a drive keeps its backslash.
        return program[..(end == 2 && program[1] == ':' ? 3 : end)];
    }

    /// <summary>All commands, for the palette.</summary>
    internal IReadOnlyList<PaletteCommand> Commands()
    {
        var list = new List<PaletteCommand>
        {
            new("Find", OpenFind, "^F"),
            new("Sort by…", ShowSortMenu, "Alt+S"),
            new("View…", ShowViewMenu, "Alt+V"),
            new("Columns…", ShowColumnsMenu),
            new("System details…", () => SystemDetailsRequested?.Invoke()),
        };
        if (_view != ProcessView.Flat && !Filtered) list.Add(new("Collapse or expand all", ToggleAll, "Alt+0"));
        list.Add(new("Refresh", Refresh, "F5"));
        list.AddRange(HostCommands?.Invoke() ?? []);
        return
        [
            .. ItemCommands().Select(command => command with { Section = "Item" }),
            .. list.Select(command => command with { Section = "List" }),
        ];
    }

    private void Copy(string text)
    {
        _app.Driver?.WriteRaw(Osc52.Build(text));
        _app.Clipboard?.TrySetClipboardData(text);
        Status($"Copied {text}");
    }

    protected override bool OnMouseEvent(Mouse mouse) => HandleMouse(mouse) || base.OnMouseEvent(mouse);

    internal bool HandleMouse(Mouse mouse)
    {
        if (mouse.Position is not { } point) return false;
        // A pointer that only moves is no sign of work in the list.
        if (mouse.Flags != MouseFlags.PositionReport) Touch();
        int delta = ListScroll.WheelDelta(mouse.Flags);
        if (delta != 0)
        {
            _top = ListScroll.ClampOffset(_top + delta, _lines.Count, VisibleRows);
            _followSelection = _index >= _top && _index < _top + VisibleRows;
            SetNeedsDraw();
            return true;
        }

        bool click = mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked);
        if (point.Y == 0 && click)
        {
            if (ViewButtonX >= 0 && point.X >= ViewButtonX && point.X < ViewButtonX + TextWidth.Columns(ViewButton)) ShowViewMenu();
            else SystemDetailsRequested?.Invoke();
            return true;
        }

        if (FindVisible && point.Y == 1 && click)
        {
            if (point.X == Viewport.Width - 1) CloseFind();
            else OpenFind();
            return true;
        }

        if (point.Y == HeadingRow && mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(mouse.ScreenPosition, new System.Drawing.Size(1, 1)), ColumnCommands());
            return true;
        }

        if (point.Y == HeadingRow && click)
        {
            foreach (var column in Columns())
            {
                if (point.X < column.X || point.X >= column.X + column.Width) continue;
                Sort(column.Id);
                return true;
            }

            return false;
        }

        int index = _top + point.Y - FirstRow;
        if (point.Y < FirstRow || point.Y >= FirstRow + VisibleRows || index >= _lines.Count) return false;
        bool twice = mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked);
        bool menu = mouse.Flags.HasFlag(MouseFlags.RightButtonClicked);
        if (!click && !twice && !menu) return false;
        LeaveFind();
        SetFocus();
        MoveTo(index);
        if (twice) RequestDetails();
        if (menu) ShowItemMenu(mouse.ScreenPosition);
        return true;
    }

    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);
}
