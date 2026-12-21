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
        if (Filtering)
        {
            _hints.Show(KeyHints.Join(KeyHints.Bound(Key.CursorDown, "↓ List"), KeyHints.Bound(Key.Enter, "Enter List"),
                KeyHints.Bound(Key.Esc, Filter.Length == 0 ? "Esc Close find" : "Esc Clear")));
            return;
        }

        var actions = new List<Hint>();
        if (_pending is null && Selected?.CanStart == true) actions.Add(KeyHints.Bound(Key.Enter, "Enter Start"));
        if (_pending is null && Selected?.CanStop == true) actions.Add(KeyHints.Bound(Key.C.WithCtrl, "^C Stop"));
        if (_pending is null && Selected?.CanRestart == true) actions.Add(KeyHints.Bound(Key.R.WithCtrl, "^R Restart"));
        if (Selected != null) actions.Add(KeyHints.Bound(Key.L.WithCtrl, "^L Logs"));
        actions.Add(KeyHints.Bound(Key.F.WithCtrl, "^F Find"));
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
        if (_windows)
        {
            int publisher = Math.Clamp((width - x) / 2, 12, 32);
            yield return new(5, "Publisher", x, publisher);
            x += publisher + 2;
        }
        else if (width >= 120)
        {
            yield return new(5, "Uptime", x, 10, true);
            x += 12;
        }
        yield return new(3, _windows ? "Display name" : "Description", x, width - x);
    }

    private readonly record struct Target(int Id, int X, string Label);
    private IEnumerable<Target> Targets()
    {
        int live = _rows.Count(x => x.IsLive), failed = _rows.Count(x => x.State == ServiceState.Failed);
        string[] parts =
        [
            _windows ? "" : $"0 Scope - {_scope}",
            $"1 Live ({live})", $"2 Failed ({failed})", $"3 All ({_rows.Count})",
            $"{(_windows ? "UAC" : "Sudo")} {_sudo}", "/ Find"
        ];
        int Width() => parts.Where(p => p.Length > 0).Sum(p => p.Length + 1) - 1;
        if (Width() > Viewport.Width) parts[5] = "";
        if (Width() > Viewport.Width && !_windows) parts[0] = $"0 {_scope}";
        if (Width() > Viewport.Width)
        {
            parts[1] = $"1 L({live})";
            parts[2] = $"2 F({failed})";
            parts[3] = $"3 A({_rows.Count})";
        }
        int x = 0;
        for (int i = 0; i < parts.Length; ++i)
        {
            if (parts[i].Length == 0) continue;
            yield return new(i, x, parts[i]);
            x += parts[i].Length + 1;
        }
    }

    private static string Publisher(ServiceInfo row) => row.Publisher.Length == 0 ? "—" : TextWidth.Clean(row.Publisher);

    // Keep the common states consistent across platforms and distinguish systemd's
    // runtime-only settings from their persistent counterparts.
    internal static Color StartupColor(string startup, Color bg)
    {
        (Color light, Color dark) pair = startup switch
        {
            "automatic" or "enabled" => (new(0x83, 0xd8, 0x9e), new(0x11, 0x67, 0x2c)),
            "manual" or "static" => (new(0x94, 0xc4, 0xff), new(0x16, 0x4e, 0x92)),
            "disabled" => (new(0xff, 0xa6, 0x78), new(0x98, 0x40, 0x13)),
            "masked" => (new(0xff, 0x87, 0x93), new(0xab, 0x12, 0x2d)),
            "masked-runtime" => (new(0xff, 0x9a, 0xc7), new(0x95, 0x19, 0x55)),
            "enabled-runtime" => (new(0xb9, 0xe7, 0x7a), new(0x48, 0x69, 0x0d)),
            "indirect" => (new(0xca, 0xad, 0xff), new(0x65, 0x35, 0x91)),
            "generated" => (new(0x76, 0xdf, 0xcd), new(0x06, 0x64, 0x58)),
            "transient" => (new(0xff, 0xd2, 0x76), new(0x81, 0x51, 0x00)),
            "linked" => (new(0x8f, 0xdc, 0xf6), new(0x00, 0x60, 0x7b)),
            "linked-runtime" => (new(0xb4, 0xb5, 0xfe), new(0x45, 0x44, 0x9b)),
            "bad" => (new(0xff, 0x71, 0x68), new(0x96, 0x12, 0x08)),
            _ => (new(0xbf, 0xc5, 0xcb), new(0x50, 0x55, 0x60))
        };
        return ColorContrast.Pick(pair.light, pair.dark, bg);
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
        var stripe = RowStripe.For(normal, defaults);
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
        {
            var style = target.Id == _mode + 1 ? selected : button;
            if (target.Id == 4) Draw(target.X, 0, target.Label, style);
            else
            {
                var key = ColorContrast.Pick(BarColors.TargetKey, new Color(0x74, 0x43, 0x00), style.Background);
                Draw(target.X, 0, target.Label[..1], new Attribute(key, style.Background));
                Draw(target.X + 1, 0, target.Label[1..], style);
            }
        }
        if (FindVisible)
        {
            Draw(0, 1, blank, normal);
            Draw(width - 1, 1, "×", button);
        }

        Draw(0, HeadingRow, blank, normal);
        var columns = Columns().ToArray();
        foreach (var column in columns)
        {
            string label = column.Name + (_sort != column.Id ? "" : _descending ? " ↓" : " ↑");
            Draw(column.X, HeadingRow, column.Right ? TextWidth.FitRight(label, column.Width) : TextWidth.Truncate(label, column.Width), accent);
        }

        for (int y = 0; y < VisibleRows; ++y)
        {
            int index = _top + y;
            if (index >= _shown.Count)
            {
                Draw(0, y + FirstRow, blank, normal);
                if (index == 0) Draw(2, y + FirstRow, "No matching services", normal);
                continue;
            }
            var row = _shown[index];
            bool isCursor = index == _index;
            Color band = ListRowStyle.Band(index, normal.Background, stripe);
            TextStyle weight = ListRowStyle.Weight(isCursor);
            var style = new Attribute(normal.Foreground, band, weight);
            Draw(0, y + FirstRow, blank, style);
            Draw(0, y + FirstRow, ListRowStyle.Gutter(isCursor), style);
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
                    5 when _windows => Publisher(row),
                    _ => Duration(row.Uptime)
                };
                var bg = style.Background.A == 0 ? background : style.Background;
                var fg = column.Id switch
                {
                    0 => PickerColors.Name(normal.Background, defaults),
                    1 => StateColor(state, bg, style.Foreground),
                    2 => StartupColor(row.Startup, bg),
                    4 when row.Pid.HasValue => ColorContrast.Pick(new(0xe0, 0xaa, 0xfc), new(0x76, 0x2b, 0x8c), bg),
                    _ => style.Foreground
                };
                var cellStyle = column.Id == 0
                    ? ListRowStyle.Name(isCursor, false, HasFocus && !Filtering, band, weight, fg)
                    : new Attribute(fg, style.Background, style.Style);
                Draw(column.X, y + FirstRow, column.Right ? TextWidth.FitRight(value, column.Width) : TextWidth.Truncate(value, column.Width),
                    cellStyle);
            }
        }
        Draw(0, height - 3, blank, normal);
        if (Selected is { } item)
            Draw(1, height - 3, TextWidth.Clean($"{item.Unit}   {item.Detail}   {(_windows ? item.DisplayName : item.Description)}"), accent);
        return true;
    }
}
