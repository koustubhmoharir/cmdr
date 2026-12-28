using Processes.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Processes.Tui;

public sealed partial class ProcessesView
{
    private const int ShownPorts = 3;

    private readonly HintsLine _hints = new() { Y = Pos.AnchorEnd(1), Height = 1, Width = Dim.Fill() };
    private readonly MessageLine _message = new() { Y = Pos.AnchorEnd(2), Height = 1, Width = Dim.Fill() };
    private string _updated = "";

    private string ViewButton => $"View: {_view}";
    private int ViewButtonX => Viewport.Width - TextWidth.Columns(ViewButton) - 1;

    private void UpdateBars()
    {
        string counts = _snapshot is null ? "" : $"{_processes} processes · {_apps} apps";
        if (Filtered)
        {
            var live = _lines.Where(line => !line.Process.Ended).ToList();
            counts = $"{live.Count} {(live.Count == 1 ? "match" : "matches")} · {ProcessFormat.Percent(live.Sum(line => line.CpuShare))}%"
                + $" · {ProcessFormat.Size(live.Sum(line => line.Memory))}";
        }

        _message.SetStatus(_marked.Count == 0 ? counts : $"{_marked.Count} marked · {counts}");
        _message.SetPosition(_status.Length == 0 ? _updated : "");
        if (_status.Length == 0) _message.ClearMessage();
        else _message.ShowMessage(TextWidth.Clean(_status), _error);

        if (Filtering)
        {
            _hints.Show(KeyHints.Join(KeyHints.Bound(Key.CursorDown, "↓ List"), KeyHints.Bound(Key.Enter, "Enter List"),
                KeyHints.Bound(Key.Esc, Filter.Length == 0 ? "Esc Close find" : "Esc Clear")));
            return;
        }

        _hints.Show(KeyHints.Join(KeyHints.Bound(Key.Enter, "Enter Details"), KeyHints.Bound(Key.Delete, "Del End"),
            KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
            KeyHints.Bound(Key.V.WithAlt, "Alt+V View"), KeyHints.Bound(Key.S.WithAlt, "Alt+S Sort"),
            KeyHints.Bound(Key.F10, "F10 Item")), CommandPalette.Hint);
    }

    // The same columns for drawing and hit testing. The less important ones go first as space runs out.
    internal readonly record struct Column(ProcessSort Id, string Name, int X, int Width, bool Right = false);

    internal IEnumerable<Column> Columns()
    {
        int width = Viewport.Width;
        int name = Math.Clamp(width * 40 / 100, 20, 48);
        yield return new(ProcessSort.Name, "Name", 2, name);
        int x = name + 4;
        yield return new(ProcessSort.Cpu, "CPU %", x, 7, true);
        x += 9;
        yield return new(ProcessSort.Memory, "Memory", x, 8, true);
        x += 10;
        if (width >= 70)
        {
            yield return new(ProcessSort.Disk, "Disk", x, 9, true);
            x += 11;
        }

        if (width >= 56)
        {
            yield return new(ProcessSort.Pid, "PID", x, 7, true);
            x += 9;
        }

        if (width - x >= 20) yield return new(ProcessSort.Command, "Command line", x, width - x);
    }

    // The parts of the top line, without those that do not fit left of the button.
    private string Summary(int columns)
    {
        if (_snapshot is not { } snapshot) return "";
        var parts = new List<string>
        {
            "CPU " + (_tracker.CpuShare is { } cpu ? cpu.ToString("0", System.Globalization.CultureInfo.CurrentCulture) + "%" : "—"),
            "Memory " + ProcessFormat.Memory(snapshot.MemoryUsed, snapshot.MemoryTotal),
            "Disk " + ProcessFormat.Rate(_tracker.DiskRate),
        };
        while (parts.Count > 0 && TextWidth.Columns(string.Join("  ·  ", parts)) > columns) parts.RemoveAt(parts.Count - 1);
        return string.Join("  ·  ", parts);
    }

    private static string Ports(IReadOnlyList<int> ports) =>
        string.Concat(ports.Take(ShownPorts).Select(port => $" :{port}")) + (ports.Count > ShownPorts ? "…" : "");

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width, height = Viewport.Height;
        if (width <= 0 || height < 3) return true;
        FitViewport();
        var normal = GetAttributeForRole(VisualRole.Normal);
        var defaults = _app.Driver?.DefaultAttribute;
        var stripe = RowStripe.For(normal, defaults);
        var cursorBand = ListRowStyle.CursorBand(normal, defaults);
        var background = normal.Background.A != 0 ? normal.Background : defaults?.Background ?? Color.None;
        var accent = new Attribute(ColorContrast.Pick(new(0x80, 0xd7, 0xee), new(0x07, 0x5c, 0x76), background), normal.Background);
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
        Draw(1, 0, Summary(Math.Max(0, ViewButtonX - 3)), normal);
        if (ViewButtonX >= 0) Draw(ViewButtonX, 0, ViewButton, button);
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

        int processors = Math.Max(1, _snapshot?.Processors ?? 1);
        for (int y = 0; y < VisibleRows; ++y)
        {
            int index = _top + y;
            if (index >= _lines.Count)
            {
                Draw(0, y + FirstRow, blank, normal);
                if (index == 0) Draw(2, y + FirstRow, _snapshot is null ? "Reading processes…" : "No matching processes", normal);
                continue;
            }

            var line = _lines[index];
            var row = line.Process;
            var info = row.Info;
            bool isCursor = index == _index;
            Color band = isCursor ? cursorBand : ListRowStyle.Band(index, normal.Background, stripe);
            TextStyle weight = ListRowStyle.Weight(isCursor);
            if (row.Ended) weight |= TextStyle.Faint;
            var style = new Attribute(normal.Foreground, band, weight);
            var bg = band.A == 0 ? background : band;
            Draw(0, y + FirstRow, blank, style);
            if (isCursor) Draw(0, y + FirstRow, ListRowStyle.Gutter(isCursor, HasFocus && !Filtering), ListRowStyle.Arrow(band));
            bool marked = _marked.Contains(row.Key);
            if (marked) Draw(1, y + FirstRow, "*", style);

            foreach (var column in columns)
            {
                if (column.Id == ProcessSort.Name)
                {
                    DrawName(column, y + FirstRow, line, marked, style, normal, defaults);
                    continue;
                }

                var (value, color) = column.Id switch
                {
                    ProcessSort.Cpu => (ProcessFormat.Percent(line.CpuShare), line.CpuShare >= 95.0 / processors
                        ? ColorContrast.Pick(new(0xff, 0xc2, 0x6b), new(0x80, 0x50, 0), bg) : style.Foreground),
                    ProcessSort.Memory => (ProcessFormat.Size(line.Memory), SizeColors.Of(line.Memory)),
                    ProcessSort.Disk => (ProcessFormat.Rate(line.DiskRate), style.Foreground),
                    ProcessSort.Pid => (info.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture), style.Foreground),
                    _ => (info.Arguments is { } arguments ? TextWidth.Clean(string.Join(' ', arguments)) : "—", PickerColors.Directory),
                };
                Draw(column.X, y + FirstRow, column.Right ? TextWidth.FitRight(value, column.Width) : TextWidth.Truncate(value, column.Width),
                    new Attribute(color, band, style.Style));
            }
        }

        return true;

        void DrawName(Column column, int y, ProcessLine line, bool marked, Attribute style, Attribute normalStyle, Attribute? terminal)
        {
            bool tree = _view != ProcessView.Flat && !Filtered;
            string mark = line.Expanded switch { true => "▾ ", false => "▸ ", _ => tree ? "  " : "" };
            string prefix = new string(' ', 2 * line.Depth) + mark;
            string count = line.IsApp || line.Expanded == false ? $" ({line.Children + 1})" : "";
            string ports = Ports(line.Ports);
            // The title gives way, so that the count and the ports stay in sight.
            int room = Math.Max(1, column.Width - TextWidth.Columns(prefix) - TextWidth.Columns(count) - TextWidth.Columns(ports));
            var name = line.IsApp ? PickerColors.FolderName(normalStyle.Background, terminal) : PickerColors.Name(normalStyle.Background, terminal);
            var named = new Attribute(name, style.Background, style.Style);

            int x = column.X, end = column.X + column.Width;
            void Part(string text, Attribute attribute)
            {
                if (x >= end || text.Length == 0) return;
                string cut = TextWidth.Truncate(text, end - x);
                Draw(x, y, cut, attribute);
                x += TextWidth.Columns(cut);
            }

            Part(prefix, style);
            Part(TextWidth.Truncate(TextWidth.Clean(line.Process.Title), room), ListRowStyle.Name(false, marked, style.Background, style.Style, name));
            Part(count, named);
            Part(ports, new Attribute(PickerColors.Count(style.Background, terminal), style.Background, style.Style));
        }
    }
}
