using Services.Core;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Services.Tui;

public sealed partial class ServicesView
{
    private readonly HintsLine _hints = new() { Y = Pos.AnchorEnd(1), Height = 1, Width = Dim.Fill() };
    private readonly MessageLine _message = new() { Y = Pos.AnchorEnd(2), Height = 1, Width = Dim.Fill() };
    private string _updated = "";

    private void UpdateBars()
    {
        _message.SetStatus($"{_shown.Count} shown  ·  {(_windows ? "Windows" : _scope.ToString())} services");
        _message.SetPosition(_status.Length == 0 ? _updated : "");
        if (_status.Length == 0) _message.ClearMessage();
        else _message.ShowMessage(TextWidth.Clean(_status), _error);
        if (_filtering)
        {
            _hints.Show(KeyHints.Join(KeyHints.Bound(Key.Enter, "Enter Apply"), KeyHints.Bound(Key.Esc, "Esc Leave filter")));
            return;
        }

        var actions = new List<Hint>();
        if (_pending is null && Selected?.CanStart == true) actions.Add(KeyHints.Bound(Key.Enter, "Enter Start"));
        if (_pending is null && Selected?.CanStop == true) actions.Add(KeyHints.Bound(Key.C.WithCtrl, "^C Stop"));
        if (_pending is null && Selected?.CanRestart == true) actions.Add(KeyHints.Bound(Key.R.WithCtrl, "^R Restart"));
        if (Selected != null) actions.Add(KeyHints.Bound(Key.L.WithCtrl, "^L Logs"));
        actions.Add(KeyHints.Bound(Key.F.WithCtrl, "/ Filter"));
        actions.Add(KeyHints.Bound(Key.F5, "F5 Refresh"));
        _hints.Show(KeyHints.Join([.. actions]), CommandPalette.Hint);
    }

    // Use the same display columns for drawing and hit testing, including the
    // right-aligned numeric columns. Drop less important fields as space runs out.
    private readonly record struct Column(int Id, string Name, int X, int Width, bool Right = false);
    private IEnumerable<Column> Columns()
    {
        int width = Viewport.Width;
        int name = width switch
        {
            >= 120 => 30,
            >= 100 => 26,
            >= 80 => Math.Min(42, width - 44),
            >= 60 => width - 27,
            _ => Math.Max(4, width - 18)
        };
        yield return new(0, "Service", 2, name);
        int x = name + 4;
        yield return new(1, "State", x, 13);
        if (width < 60) yield break;
        x += 15;
        yield return new(4, "PID", x, 7, true);
        if (width < 80) yield break;
        x += 9;
        yield return new(2, "Startup", x, 15);
        if (width < 100) yield break;
        x += 17;
        if (width >= 120 && !_windows)
        {
            yield return new(5, "Uptime", x, 10, true);
            x += 12;
        }
        yield return new(3, _windows ? "Display name" : "Description", x, width - x);
    }

    private readonly record struct Target(int Id, int X, string Label);
    private IEnumerable<Target> Targets()
    {
        var parts = HeaderParts();
        int x = 0;
        for (int i = 0; i < 5; ++i)
        {
            if (_windows && i == 0) continue;
            // Always leave enough space to see a filter being typed.
            if (_filtering && x + TextWidth.Columns(parts[i]) > Viewport.Width - 18) break;
            yield return new(i, x, parts[i]);
            x += TextWidth.Columns(parts[i]) + 1;
        }
        int room = Viewport.Width - x - 3;
        if (room < 2) yield break;
        string query = _filter.Length == 0 && !_filtering ? "Filter" : _filter;
        var text = TextWidth.Truncate("/ " + query + (_filtering ? "▏" : ""), room);
        yield return new(5, x, text);
        if (_filter.Length > 0) yield return new(6, x + TextWidth.Columns(text) + 1, "×");
    }

    private static string Duration(TimeSpan? time) => time switch
    {
        null => "—",
        { Days: > 0 } span => $"{span.Days}d {span.Hours}h",
        { Hours: > 0 } span => $"{span.Hours}h {span.Minutes}m",
        { } span => $"{span.Minutes}m {span.Seconds}s"
    };

    private static Color StateColor(ServiceState state, Color background, Color foreground) => state switch
    {
        ServiceState.Running or ServiceState.Active => ColorContrast.Pick(new(0x7e, 0xd7, 0x9d), new(0x11, 0x67, 0x2c), background),
        ServiceState.Failed => ColorContrast.Pick(new(0xff, 0x88, 0x88), new(0xad, 0x13, 0x25), background),
        ServiceState.Starting or ServiceState.Stopping or ServiceState.Restarting or ServiceState.Pausing or ServiceState.Continuing =>
            ColorContrast.Pick(new(0xff, 0xc2, 0x6b), new(0x80, 0x50, 0), background),
        ServiceState.Paused => Accent(background),
        _ => foreground
    };

    private static Color Accent(Color background) => ColorContrast.Pick(new(0x80, 0xd7, 0xee), new(0x07, 0x5c, 0x76), background);

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width, height = Viewport.Height;
        if (width <= 0 || height < 3) return true;
        EnsureVisible();
        var normal = GetAttributeForRole(VisualRole.Normal);
        var defaults = _app.Driver?.DefaultAttribute;
        var stripe = new Attribute(normal.Foreground, RowStripe.For(normal, defaults));
        var selected = SelectionColors.OnOwnColor(normal, defaults, !HasFocus);
        var background = normal.Background.A != 0 ? normal.Background : defaults?.Background ?? Color.None;
        var accent = new Attribute(Accent(background), normal.Background);
        var button = new Attribute(BarColors.TargetText, BarColors.TargetBackground);
        string blank = new(' ', width);

        void Draw(int x, int y, string text, Attribute style)
        {
            if (x >= width || y >= height - 2) return;
            SetAttribute(style);
            Move(x, y);
            AddStr(TextWidth.Truncate(text, width - x));
        }

        Draw(0, 0, blank, normal);
        foreach (var target in Targets())
            Draw(target.X, 0, target.Label, target.Id == _mode + 1 ? selected : target.Id == 5 ? accent : button);

        Draw(0, 1, blank, normal);
        var columns = Columns().ToArray();
        foreach (var column in columns)
        {
            string label = column.Name + (_sort != column.Id ? "" : _descending ? " ↓" : " ↑");
            Draw(column.X, 1, column.Right ? TextWidth.FitRight(label, column.Width) : TextWidth.Truncate(label, column.Width), accent);
        }

        for (int y = 0; y < VisibleRows; ++y)
        {
            int index = _top + y;
            if (index >= _shown.Count)
            {
                Draw(0, y + 2, blank, normal);
                if (index == 0) Draw(2, y + 2, "No matching services", normal);
                continue;
            }
            var row = _shown[index];
            var style = index == _index ? selected : index % 2 == 1 ? stripe : normal;
            Draw(0, y + 2, blank, style);
            if (index == _index) Draw(0, y + 2, "›", style);
            var state = _pending is { } p && SameUnit(p.Unit, row.Unit) && p.Scope == _scope
                ? p.Action switch
                {
                    ServiceAction.Start => ServiceState.Starting,
                    ServiceAction.Stop => ServiceState.Stopping,
                    _ => ServiceState.Restarting
                } : row.State;
            string glyph = state switch
            {
                ServiceState.Running or ServiceState.Active => "●",
                ServiceState.Failed => "×",
                ServiceState.Stopped => "○",
                ServiceState.Paused => "◆",
                ServiceState.Unknown => "?",
                _ => "~"
            };
            foreach (var column in columns)
            {
                string value = column.Id switch
                {
                    0 => !_windows && row.Unit.EndsWith(".service", StringComparison.Ordinal) ? row.Unit[..^8] : row.Unit,
                    1 => $"{glyph} {state}",
                    2 => row.Startup,
                    3 => TextWidth.Clean(_windows ? row.DisplayName : row.Description),
                    4 => row.Pid?.ToString() ?? "—",
                    _ => Duration(row.Uptime)
                };
                var color = style;
                if (column.Id == 1)
                {
                    var bg = style.Background.A == 0 ? background : style.Background;
                    color = new Attribute(StateColor(state, bg, style.Foreground), style.Background);
                }
                Draw(column.X, y + 2, column.Right ? TextWidth.FitRight(value, column.Width) : TextWidth.Truncate(value, column.Width), color);
            }
        }
        Draw(0, height - 3, blank, normal);
        if (Selected is { } item)
            Draw(1, height - 3, TextWidth.Clean($"{item.Unit}   {item.Detail}   {(_windows ? item.DisplayName : item.Description)}"), accent);
        return true;
    }
}
