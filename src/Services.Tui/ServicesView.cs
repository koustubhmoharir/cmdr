using Services.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Services.Tui;

public sealed partial class ServicesView : View
{
    private readonly IApplication _app;
    private readonly bool _windows;
    // Whether the host has the rights of an administrator, so that there is nothing to elevate.
    private readonly bool _elevated;

    /// <summary>What is said of the user scope when the host runs as root.</summary>
    public const string UserScopeUnavailable = "User services belong to your own systemd, which smgr run as root cannot ask.";

    /// <summary>Commands of the host, which the menu and the palette list last.</summary>
    public Func<IEnumerable<PaletteCommand>>? HostCommands { get; set; }

    private bool SameUnit(string? a, string? b) => string.Equals(a, b, _windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private IReadOnlyList<ServiceInfo> _rows = [];
    private List<ServiceInfo> _shown = [];
    private int _index, _top, _mode;
    private bool _followSelection = true;
    private string _status = "", _sudo = "Ask";
    private bool _error;
    private string? _selectionUnit;
    private (ServiceScope Scope, string Unit, ServiceAction Action)? _pending;
    private int _sort;
    private bool _descending;
    private ServiceInfo? _pendingRow;
    private ServiceScope _scope;

    public ServicesView(IApplication app, bool windows = false, bool elevated = false)
    {
        _app = app;
        _windows = windows;
        _elevated = elevated;
        CanFocus = true;
        _findRow = CreateFindRow();
        Add(_hints, _message, _findRow);
        UpdateBars();
    }

    public ServiceScope Scope => _scope;
    public ServiceInfo? Selected => _index >= 0 && _index < _shown.Count ? _shown[_index] : null;
    public event Action? RefreshRequested, ScopeChanged, SudoRequested;
    public event Action<ServiceInfo, ServiceAction>? ActionRequested;
    public event Action<ServiceInfo, bool>? LogsRequested;

    public void UpdateRows(IReadOnlyList<ServiceInfo> rows)
    {
        _rows = rows;
        _updated = $"Updated {DateTime.Now:HH:mm:ss}";
        if (_status is "Checking services…" or UserScopeUnavailable || _status.StartsWith("Service list stale", StringComparison.Ordinal))
        {
            _status = "";
            _error = false;
        }
        Rebuild(preserveScroll: true);
    }

    public void Status(string message, bool error = false)
    {
        _status = message;
        _error = error;
        UpdateBars();
    }

    public void Pending(ServiceScope scope, string unit, ServiceAction? action)
    {
        _pendingRow = action is not null && scope == _scope
            ? _rows.FirstOrDefault(row => SameUnit(row.Unit, unit)) ?? _pendingRow
            : null;
        _pending = action is { } a ? (scope, unit, a) : null;
        _status = action is null ? "" : $"{action}: {unit}";
        _error = false;
        Rebuild();
    }
    public void SetSudoMode(string mode) { _sudo = mode; Redraw(); }

    private void Redraw()
    {
        UpdateBars();
        SetNeedsDraw();
    }

    private void Rebuild(bool preserveScroll = false)
    {
        string? selected = _selectionUnit ?? Selected?.Unit;
        IEnumerable<ServiceInfo> source = _rows;
        bool pendingInScope = _pending is { } pending && pending.Scope == _scope;
        if (pendingInScope && _pendingRow is not null && !_rows.Any(row => SameUnit(row.Unit, _pendingRow.Unit)))
            source = source.Append(_pendingRow);

        string[] terms = Filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtered = source.Where(row =>
            (_mode == 2 || (_mode == 1 ? row.State == ServiceState.Failed : row.IsLive)
             || (pendingInScope && SameUnit(row.Unit, _pending!.Value.Unit))) &&
            terms.All(term => row.Unit.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                              row.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                              (_windows && (row.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                                            row.Publisher.Contains(term, StringComparison.OrdinalIgnoreCase)))));

        int Compare(ServiceInfo a, ServiceInfo b)
        {
            int result = _sort switch
            {
                1 => StringComparer.OrdinalIgnoreCase.Compare(a.State.ToString(), b.State.ToString()),
                2 => StringComparer.OrdinalIgnoreCase.Compare(a.Startup, b.Startup),
                3 => StringComparer.OrdinalIgnoreCase.Compare(_windows ? a.DisplayName : a.Description, _windows ? b.DisplayName : b.Description),
                4 => Nullable.Compare(a.Pid, b.Pid),
                5 when _windows => StringComparer.OrdinalIgnoreCase.Compare(a.Publisher, b.Publisher),
                5 => Nullable.Compare(a.Uptime, b.Uptime),
                _ => StringComparer.OrdinalIgnoreCase.Compare(a.Unit, b.Unit),
            };
            // Missing values follow known values regardless of the direction.
            if (_sort == 4 && a.Pid.HasValue != b.Pid.HasValue) return a.Pid.HasValue ? -1 : 1;
            if (_sort == 5)
            {
                bool knownA = _windows ? a.Publisher.Length > 0 : a.Uptime.HasValue;
                bool knownB = _windows ? b.Publisher.Length > 0 : b.Uptime.HasValue;
                if (knownA != knownB) return knownA ? -1 : 1;
            }
            if (_descending) result = -result;
            return result != 0 ? result : StringComparer.OrdinalIgnoreCase.Compare(a.Unit, b.Unit);
        }
        _shown = filtered.ToList();
        _shown.Sort(Compare);
        int found = _shown.FindIndex(row => SameUnit(row.Unit, selected));
        _index = found >= 0 ? found : Math.Clamp(_index, 0, Math.Max(0, _shown.Count - 1));
        _selectionUnit ??= Selected?.Unit;
        if (!preserveScroll) _followSelection = true;
        FitViewport();
        Redraw();
    }

    internal void Sort(int column)
    {
        if (column is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(column));
        if (_sort == column) _descending = !_descending;
        else { _sort = column; _descending = false; }
        Rebuild();
    }

    private void ChooseSort()
    {
        string[] names = ["Service", "State", "Startup", _windows ? "Display name" : "Description", "PID", _windows ? "Publisher" : "Uptime"];
        var commands = names.Select((name, column) => new PaletteCommand(name, () => Sort(column))).ToArray();
        CommandPalette.Show(_app, commands);
    }
    private int HeadingRow => FindVisible ? 2 : 1;
    private int FirstRow => HeadingRow + 1;
    private int VisibleRows => Math.Max(0, Viewport.Height - FirstRow - 3);
    private void EnsureVisible()
    {
        _followSelection = true;
        FitViewport();
    }

    // Redraws and periodic refreshes must allow a wheel-scrolled selection to stay off screen.
    private void FitViewport()
    {
        int height = Math.Max(1, VisibleRows);
        if (_followSelection) _top = Math.Clamp(_top, _index - height + 1, _index);
        _top = ListScroll.ClampOffset(_top, _shown.Count, height);
    }

    internal bool HandleKey(Key key)
    {
        if (Filtering) return HandleFindKey(key);
        if (key == Key.F.WithCtrl || (!key.IsCtrl && !key.IsAlt && key.AsRune.Value == '/')) { OpenFind(); return true; }
        if (FindVisible)
        {
            if (key == Key.Esc) { _findRow.Escape(CloseFind); return true; }
            if ((key == Key.CursorUp && _index == 0) || key == Key.Tab || key == Key.Tab.WithShift)
            {
                ListFindRow.ResumeEditing(FindBox);
                return true;
            }
        }
        if (!_windows && (key == Key.D0 || key == Key.S)) { ChooseScope(); return true; }
        if (key == Key.O) { ChooseSort(); return true; }
        if (key == Key.F10)
        {
            EnsureVisible();
            SetNeedsDraw();
            var anchor = ViewportToScreen(new System.Drawing.Point(2, _index - _top + FirstRow));
            CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), Commands());
            return true;
        }
        if (key == CommandPalette.OpenKey) { CommandPalette.Show(_app, Commands()); return true; }
        if (key == Key.I)
        {
            if (Selected is { } item)
            {
                string details = _windows
                    ? $"{TextWidth.Clean(item.DisplayName)}\nPublisher  {Publisher(item)}\n{TextWidth.Clean(item.Description)}\n\n{item.State}   {item.Detail}\nStartup {item.Startup}   PID {item.Pid?.ToString() ?? "—"}"
                    : $"{TextWidth.Clean(item.Description)}\n\n{_scope}   {item.State}   {item.Detail}\nStartup {item.Startup}   PID {item.Pid?.ToString() ?? "—"}   Uptime {Duration(item.Uptime)}";
                if (_error) details += $"\n\n{_status}";
                Confirm.Choose(_app, this, item.Unit, details, ["Close"], _ => { });
            }
            else if (_error) Confirm.Error(_app, this, "Services", _status);
            return true;
        }
        if (key == Key.C)
        {
            if (Selected is { } row)
            {
                _app.Driver?.WriteRaw(Osc52.Build(row.Unit));
                _app.Clipboard?.TrySetClipboardData(row.Unit);
                Status($"Copied {row.Unit}");
            }
            return true;
        }
        int old = _index;
        if (key == Key.CursorUp) _index--;
        else if (key == Key.CursorDown || key == Key.J) _index++;
        else if (key == Key.K) _index--;
        else if (key == Key.PageUp) _index -= Math.Max(1, VisibleRows);
        else if (key == Key.PageDown) _index += Math.Max(1, VisibleRows);
        else if (key == Key.Home || key == Key.G) _index = 0;
        else if (key == Key.End || key == Key.G.WithShift) _index = _shown.Count - 1;
        else if (key == Key.D1 || key == Key.D2 || key == Key.D3) { _mode = key == Key.D1 ? 0 : key == Key.D2 ? 1 : 2; Rebuild(); return true; }
        else if (key == Key.F5) { RefreshRequested?.Invoke(); return true; }
        else if (key == Key.Enter) { Act(ServiceAction.Start); return true; }
        else if (key == Key.C.WithCtrl) { Act(ServiceAction.Stop); return true; }
        else if (key == Key.R.WithCtrl) { Act(ServiceAction.Restart); return true; }
        else if (key == Key.L.WithCtrl) { if (Selected is { } row) LogsRequested?.Invoke(row, false); return true; }
        else return FindVisible && _findRow.EditFromList(key);
        _index = Math.Clamp(_index, 0, Math.Max(0, _shown.Count - 1));
        if (old != _index || !_followSelection)
        {
            _selectionUnit = Selected?.Unit;
            EnsureVisible();
            Redraw();
        }
        return true;
    }
    private void ChooseScope()
    {
        var anchor = ViewportToScreen(new System.Drawing.Point(0, 0));
        var choices = Enum.GetValues<ServiceScope>().Select(scope =>
            new PaletteCommand($"{(scope == _scope ? "●" : " ")} {scope}", () => SetScope(scope))).ToArray();
        CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), choices);
    }

    internal void SetScope(ServiceScope scope)
    {
        if (_windows || _scope == scope) return;
        _scope = scope;
        _rows = [];
        _selectionUnit = null;
        _index = _top = 0;
        Rebuild();
        ScopeChanged?.Invoke();
    }
    internal IReadOnlyList<PaletteCommand> Commands()
    {
        // A poll can remove a service while a menu is open. Never redirect
        // an already displayed command to the row which took its place.
        var scope = _scope;
        var unit = Selected?.Unit;
        Action ForTarget(Action action) => () =>
        {
            if (_scope == scope && SameUnit(Selected?.Unit, unit)) action();
            else Status("Service selection changed. Open the menu again.", true);
        };
        var commands = new List<PaletteCommand>();
        if (_pending is null && Selected?.CanStart == true)
            commands.Add(new("Start", ForTarget(() => Act(ServiceAction.Start)), "Enter"));
        if (_pending is null && Selected?.CanStop == true)
            commands.Add(new("Stop", ForTarget(() => Act(ServiceAction.Stop)), "^C"));
        if (_pending is null && Selected?.CanRestart == true)
            commands.Add(new("Restart", ForTarget(() => Act(ServiceAction.Restart)), "^R"));
        if (Selected is { } row)
        {
            commands.Add(new("Logs", ForTarget(() => LogsRequested?.Invoke(row, false)), "^L"));
            if (!_windows && !_elevated && _scope == ServiceScope.System && _sudo != "Off")
                commands.Add(new("Logs with sudo", ForTarget(() => LogsRequested?.Invoke(row, true))));
            commands.Add(new("Details", ForTarget(() => HandleKey(Key.I)), "i"));
            commands.Add(new(_windows ? "Copy service name" : "Copy unit", ForTarget(() => HandleKey(Key.C)), "c"));
        }
        commands.Add(new("Find", OpenFind, "^F"));
        commands.Add(new("Sort by", ChooseSort, "o"));
        commands.Add(new("Refresh", () => RefreshRequested?.Invoke(), "F5"));
        if (!_windows) commands.Add(new("Change scope", ChooseScope, "0"));
        if (!_elevated) commands.Add(new(_windows ? "UAC mode" : "Sudo mode", () => SudoRequested?.Invoke()));
        commands.AddRange(HostCommands?.Invoke() ?? []);
        return commands;
    }

    private void Act(ServiceAction action)
    {
        if (_pending != null || Selected is not { } row) return;
        bool available = action switch
        {
            ServiceAction.Start => row.CanStart,
            ServiceAction.Stop => row.CanStop,
            _ => row.CanRestart
        };
        if (available) ActionRequested?.Invoke(row, action);
    }

    protected override bool OnMouseEvent(Mouse mouse) => HandleMouse(mouse) || base.OnMouseEvent(mouse);

    internal bool HandleMouse(Mouse mouse)
    {
        if (mouse.Position is not { } point) return false;
        int delta = ListScroll.WheelDelta(mouse.Flags);
        if (delta != 0)
        {
            _top = ListScroll.ClampOffset(_top + delta, _shown.Count, VisibleRows);
            _followSelection = _index >= _top && _index < _top + VisibleRows;
            SetNeedsDraw();
            return true;
        }
        if (point.Y == Viewport.Height - 3 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            LeaveFind();
            return HandleKey(Key.I);
        }
        if (point.Y == 0 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            int hit = -1;
            foreach (var target in Targets())
                if (point.X >= target.X && point.X < target.X + TextWidth.Columns(target.Label)) hit = target.Id;
            switch (hit)
            {
                case 0: ChooseScope(); break;
                case 1: case 2: case 3: _mode = hit - 1; Rebuild(); break;
                case 4: SudoRequested?.Invoke(); break;
                default: return false;
            }
            return true;
        }
        if (FindVisible && point.Y == 1 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            if (point.X == Viewport.Width - 1) CloseFind();
            else OpenFind();
            return true;
        }
        if (point.Y == HeadingRow && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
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
        if (point.Y < FirstRow || point.Y >= FirstRow + VisibleRows || index >= _shown.Count) return false;
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) || mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            LeaveFind(); SetFocus(); _index = index; _selectionUnit = Selected?.Unit;
            EnsureVisible();
            Redraw();
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) && Selected is { } row) LogsRequested?.Invoke(row, false);
            if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked)) CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(mouse.ScreenPosition, new System.Drawing.Size(1, 1)), Commands());
            return true;
        }
        return false;
    }
    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);
}
