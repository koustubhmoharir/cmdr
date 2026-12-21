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
    private bool SameUnit(string? a, string? b) => string.Equals(a, b, _windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private IReadOnlyList<ServiceInfo> _rows = [];
    private List<ServiceInfo> _shown = [];
    private int _index, _top, _mode;
    private string _status = "", _sudo = "Ask", _filter = "";
    private bool _filtering, _error;
    private string? _selectionUnit;
    private (ServiceScope Scope, string Unit, ServiceAction Action)? _pending;
    private int _sort;
    private bool _descending;
    private ServiceInfo? _pendingRow;
    private ServiceScope _scope;

    public ServicesView(IApplication app, bool windows = false)
    {
        _app = app;
        _windows = windows;
        CanFocus = true;
        Add(_hints, _message);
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
        if (_status == "Checking services…" || _status.StartsWith("Service list stale", StringComparison.Ordinal))
        {
            _status = "";
            _error = false;
        }
        Rebuild();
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

    private void Rebuild()
    {
        string? selected = _selectionUnit ?? Selected?.Unit;
        IEnumerable<ServiceInfo> source = _rows;
        bool pendingInScope = _pending is { } pending && pending.Scope == _scope;
        if (pendingInScope && _pendingRow is not null && !_rows.Any(row => SameUnit(row.Unit, _pendingRow.Unit)))
            source = source.Append(_pendingRow);

        string[] terms = _filter.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var filtered = source.Where(row =>
            (_mode == 2 || (_mode == 1 ? row.State == ServiceState.Failed : row.IsLive)
             || (pendingInScope && SameUnit(row.Unit, _pending!.Value.Unit))) &&
            terms.All(term => row.Unit.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                              row.Description.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                              (_windows && row.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase))));

        int Compare(ServiceInfo a, ServiceInfo b)
        {
            int result = _sort switch
            {
                1 => StringComparer.OrdinalIgnoreCase.Compare(a.State.ToString(), b.State.ToString()),
                2 => StringComparer.OrdinalIgnoreCase.Compare(a.Startup, b.Startup),
                3 => StringComparer.OrdinalIgnoreCase.Compare(_windows ? a.DisplayName : a.Description, _windows ? b.DisplayName : b.Description),
                4 => Nullable.Compare(a.Pid, b.Pid),
                5 => Nullable.Compare(a.Uptime, b.Uptime),
                _ => StringComparer.OrdinalIgnoreCase.Compare(a.Unit, b.Unit),
            };
            // Missing values follow known values regardless of the direction.
            if (_sort == 4 && a.Pid.HasValue != b.Pid.HasValue) return a.Pid.HasValue ? -1 : 1;
            if (_sort == 5 && a.Uptime.HasValue != b.Uptime.HasValue) return a.Uptime.HasValue ? -1 : 1;
            if (_descending) result = -result;
            return result != 0 ? result : StringComparer.OrdinalIgnoreCase.Compare(a.Unit, b.Unit);
        }
        _shown = filtered.ToList();
        _shown.Sort(Compare);
        int found = _shown.FindIndex(row => SameUnit(row.Unit, selected));
        _index = found >= 0 ? found : Math.Clamp(_index, 0, Math.Max(0, _shown.Count - 1));
        _selectionUnit ??= Selected?.Unit;
        EnsureVisible();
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
        string[] names = _windows ? ["Service", "State", "Startup", "Display name", "PID"] : ["Service", "State", "Startup", "Description", "PID", "Uptime"];
        var commands = names.Select((name, column) => new PaletteCommand(name, () => Sort(column))).ToArray();
        CommandPalette.Show(_app, commands);
    }
    private int VisibleRows => Math.Max(0, Viewport.Height - 5);
    private void EnsureVisible()
    {
        int height = Math.Max(1, VisibleRows);
        _top = Math.Clamp(_top, _index - height + 1, _index);
        _top = Math.Clamp(_top, 0, Math.Max(0, _shown.Count - height));
    }

    internal bool HandleKey(Key key)
    {
        if (_filtering)
        {
            if (key == Key.CursorUp || key == Key.CursorDown || key == Key.PageDown || key == Key.PageUp)
            {
                _filtering = false;
                Redraw();
                return HandleKey(key);
            }
            if (key == Key.Esc || key == Key.Enter) { _filtering = false; Redraw(); return true; }
            if (key == Key.Backspace) { if (_filter.Length > 0) _filter = _filter[..(_filter.Length - (char.IsLowSurrogate(_filter[^1]) && _filter.Length > 1 ? 2 : 1))]; Rebuild(); return true; }
            if (!key.IsCtrl && !key.IsAlt && key.AsRune != default && !System.Text.Rune.IsControl(key.AsRune)) { _filter += key.AsRune.ToString(); Rebuild(); return true; }
            return false;
        }
        if (key == Key.F.WithCtrl || (!key.IsCtrl && !key.IsAlt && key.AsRune.Value == '/')) { _filtering = true; Redraw(); return true; }
        if (key == Key.Esc && _filter.Length > 0) { _filter = ""; Rebuild(); return true; }
        if (key == Key.S && !_windows) { ChangeScope(); return true; }
        if (key == Key.O) { ChooseSort(); return true; }
        if (key == Key.F10.WithShift)
        {
            var anchor = ViewportToScreen(new System.Drawing.Point(2, _index - _top + 2));
            CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(anchor, new System.Drawing.Size(1, 1)), Commands());
            return true;
        }
        if (key == CommandPalette.OpenKey) { CommandPalette.Show(_app, Commands()); return true; }
        if (key == Key.I)
        {
            if (Selected is { } item)
            {
                string details = _windows
                    ? $"{TextWidth.Clean(item.DisplayName)}\n{TextWidth.Clean(item.Description)}\n\n{item.State}   {item.Detail}\nStartup {item.Startup}   PID {item.Pid?.ToString() ?? "—"}"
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
        else return false;
        _index = Math.Clamp(_index, 0, Math.Max(0, _shown.Count - 1));
        if (old != _index)
        {
            _selectionUnit = Selected?.Unit;
            EnsureVisible();
            Redraw();
        }
        return true;
    }
    private void ChangeScope()
    {
        _scope = _scope == ServiceScope.System ? ServiceScope.User : ServiceScope.System;
        _rows = [];
        _selectionUnit = null;
        _index = _top = 0;
        Rebuild();
        ScopeChanged?.Invoke();
    }
    private IReadOnlyList<string> HeaderParts()
    {
        bool compact = Viewport.Width < 80;
        string Active(int mode, string text) => _mode == mode ? $"[{text}]" : text;
        return
        [
            compact ? $"{_scope}▾" : $" {_scope} ▾ ",
            Active(0, compact ? $"L{_rows.Count(x => x.IsLive)}" : $"Live {_rows.Count(x => x.IsLive)}"),
            Active(1, compact ? $"F{_rows.Count(x => x.State == ServiceState.Failed)}" : $"Failed {_rows.Count(x => x.State == ServiceState.Failed)}"),
            Active(2, compact ? $"A{_rows.Count}" : $"All {_rows.Count}"),
            _windows ? (compact ? $"UAC:{_sudo}" : $"UAC {_sudo}") : (compact ? $"S:{_sudo}" : $"Sudo {_sudo}"),
        ];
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
            if (!_windows && _scope == ServiceScope.System && _sudo != "Off")
                commands.Add(new("Logs with sudo", ForTarget(() => LogsRequested?.Invoke(row, true))));
            commands.Add(new("Details", ForTarget(() => HandleKey(Key.I)), "i"));
            commands.Add(new(_windows ? "Copy service name" : "Copy unit", ForTarget(() => HandleKey(Key.C)), "c"));
        }
        commands.Add(new("Filter", () => HandleKey(Key.F.WithCtrl), "^F"));
        commands.Add(new("Sort by", ChooseSort, "o"));
        commands.Add(new("Refresh", () => RefreshRequested?.Invoke(), "F5"));
        if (!_windows) commands.Add(new("Change scope", ChangeScope, "s"));
        commands.Add(new(_windows ? "UAC mode" : "Sudo mode", () => SudoRequested?.Invoke()));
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
        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp)) return HandleKey(Key.CursorUp);
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown)) return HandleKey(Key.CursorDown);
        if (point.Y == Viewport.Height - 3 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            _filtering = false;
            Redraw();
            return HandleKey(Key.I);
        }
        if (point.Y == 0 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            int hit = -1;
            foreach (var target in Targets())
                if (point.X >= target.X && point.X < target.X + TextWidth.Columns(target.Label)) hit = target.Id;
            switch (hit)
            {
                case 0: ChangeScope(); break;
                case 1: case 2: case 3: _mode = hit - 1; Rebuild(); break;
                case 4: SudoRequested?.Invoke(); break;
                case 5: _filtering = true; SetFocus(); Redraw(); break;
                case 6: _filter = ""; _filtering = false; Rebuild(); break;
                default: return false;
            }
            return true;
        }
        if (point.Y == 1 && mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            foreach (var column in Columns())
            {
                if (point.X < column.X || point.X >= column.X + column.Width) continue;
                Sort(column.Id);
                return true;
            }
            return false;
        }
        int index = _top + point.Y - 2;
        if (point.Y < 2 || point.Y >= 2 + VisibleRows || index >= _shown.Count) return false;
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) || mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            SetFocus(); _filtering = false; _index = index; _selectionUnit = Selected?.Unit; Redraw();
            if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) && Selected is { } row) LogsRequested?.Invoke(row, false);
            if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked)) CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(mouse.ScreenPosition, new System.Drawing.Size(1, 1)), Commands());
            return true;
        }
        return false;
    }
    protected override bool OnKeyDown(Key key) => HandleKey(key) || base.OnKeyDown(key);
}
