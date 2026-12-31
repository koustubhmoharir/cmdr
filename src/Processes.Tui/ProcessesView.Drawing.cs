using System.Globalization;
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
    private const string Separator = " · ";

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
            // The figures of the virtual machine hold those of the processes of the distros.
            var summed = live.Exists(line => line.Kind == LineKind.Wsl) ? live.Where(line => line.Process.Key.System.Length == 0).ToList() : live;
            counts = $"{live.Count} {(live.Count == 1 ? "match" : "matches")} · {ProcessFormat.Percent(summed.Sum(line => line.CpuShare))}%"
                + $" · {ProcessFormat.Size(summed.Sum(line => line.Memory))}";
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

    private enum Level { Plain, Warning, Error }

    // A part of the top line. Those with the lowest rank go first when the line does not fit.
    private readonly record struct Part(string Text, int Rank, Level Level = Level.Plain);

    // The parts of the top line, without those that do not fit left of the button.
    private List<Part> Summary(int columns)
    {
        var parts = new List<Part>();
        if (_snapshot is not { } snapshot) return parts;
        var system = snapshot.System;
        parts.Add(new("CPU " + (_tracker.CpuShare is { } cpu ? cpu.ToString("0", CultureInfo.CurrentCulture) + "%" : "—"), 1));
        parts.Add(new("Memory " + ProcessFormat.Memory(snapshot.MemoryUsed, snapshot.MemoryTotal), 3));
        if (_windows && system is { CommitUsed: { } commit, CommitLimit: > 0 and { } limit })
        {
            double share = (double)commit / limit;
            parts.Add(new("Committed " + ProcessFormat.Memory(commit, limit), 4,
                share >= 0.95 ? Level.Error : share >= 0.85 ? Level.Warning : Level.Plain));
        }

        if (!_windows && system is { SwapUsed: { } swap, SwapTotal: > 0 and { } total })
            parts.Add(new("Swap " + ProcessFormat.Swap(swap, total), 2));
        parts.Add(new((_windows ? "I/O " : "Disk ") + ProcessFormat.Rate(_tracker.DiskRate), 0));
        if (!_windows && system.Pressure is { } pressure && pressure.Some.Last10 >= 1)
            parts.Add(new($"Waiting for memory {pressure.Some.Last10.ToString("0", CultureInfo.CurrentCulture)}%", 4, Level.Warning));

        while (parts.Count > 0 && TextWidth.Columns(string.Join(Separator, parts.Select(part => part.Text))) > columns)
            parts.Remove(parts.MinBy(part => part.Rank));
        return parts;
    }

    private static string Ports(IReadOnlyList<int> ports) =>
        string.Concat(ports.Take(ShownPorts).Select(port => $" :{port}")) + (ports.Count > ShownPorts ? "…" : "");

    private static Color Warning(Color background) => ColorContrast.Pick(new(0xff, 0xc2, 0x6b), new(0x80, 0x50, 0), background);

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
        int at = 1;
        foreach (var part in Summary(Math.Max(0, ViewButtonX - 3)))
        {
            if (at > 1)
            {
                Draw(at, 0, Separator, normal);
                at += TextWidth.Columns(Separator);
            }

            var color = part.Level switch
            {
                Level.Warning => Warning(background),
                Level.Error => ColorContrast.Pick(StatusColors.Error, new(0xa0, 0x1c, 0x1c), background),
                _ => normal.Foreground,
            };
            Draw(at, 0, part.Text, new Attribute(color, normal.Background));
            at += TextWidth.Columns(part.Text);
        }

        if (ViewButtonX >= 0) Draw(ViewButtonX, 0, ViewButton, button);
        if (FindVisible)
        {
            Draw(0, 1, blank, normal);
            Draw(width - 1, 1, "×", button);
        }

        Draw(0, HeadingRow, blank, normal);
        var columns = Columns();
        foreach (var column in columns)
        {
            string label = column.Name + (_sort != column.Id ? "" : _descending ? " ↓" : " ↑");
            Draw(column.X, HeadingRow, column.Right ? TextWidth.FitRight(label, column.Width) : TextWidth.Truncate(label, column.Width), accent);
        }

        int processors = Math.Max(1, _snapshot?.Processors ?? 1);
        var now = _clock.GetUtcNow();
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

            // A distro that is not read has no figures, and a line that is no process has no PID and no command.
            bool unread = line.Distro is { State: not WslState.Current };
            bool noProcess = line.Kind is LineKind.Distro or LineKind.Cache;
            bool uncounted = unread || line.Kind == LineKind.Cache;

            (string, Color) Size(long? bytes) => (ProcessFormat.Column(bytes), bytes is > 0 and { } size ? SizeColors.Of(size) : style.Foreground);

            foreach (var column in columns)
            {
                if (column.Id == ProcessSort.Name)
                {
                    DrawName(column, y + FirstRow, line, marked, style, normal, defaults);
                    continue;
                }

                var (value, color) = column.Id switch
                {
                    ProcessSort.Cpu or ProcessSort.Memory when unread => ("—", style.Foreground),
                    ProcessSort.CpuTime or ProcessSort.Threads when uncounted => ("—", style.Foreground),
                    ProcessSort.Pid or ProcessSort.Command when noProcess => ("", style.Foreground),
                    ProcessSort.Cpu => (ProcessFormat.Percent(line.CpuShare),
                        line.CpuShare >= 95.0 / processors ? Warning(bg) : style.Foreground),
                    ProcessSort.Memory => Size(line.Memory),
                    ProcessSort.Resident => Size(line.Resident),
                    ProcessSort.Commit => Size(line.Commit),
                    ProcessSort.Swap => Size(line.Swap),
                    ProcessSort.Disk => (ProcessFormat.Rate(line.DiskRate), style.Foreground),
                    ProcessSort.Read => (ProcessFormat.Rate(line.ReadRate), style.Foreground),
                    ProcessSort.Written => (ProcessFormat.Rate(line.WriteRate), style.Foreground),
                    ProcessSort.CpuTime => (line.CpuTime < TimeSpan.FromSeconds(1) ? "–" : ProcessFormat.Time(line.CpuTime), style.Foreground),
                    ProcessSort.Threads => (ProcessFormat.Count(line.Threads), style.Foreground),
                    ProcessSort.Handles => (ProcessFormat.Count(line.Handles), style.Foreground),
                    ProcessSort.User => (User(line, column.Width), style.Foreground),
                    ProcessSort.Started => (info.StartTime is { } started ? ProcessFormat.Started(started, now, _clock.LocalTimeZone) : "—",
                        style.Foreground),
                    ProcessSort.Pid => (info.Key.Pid.ToString(CultureInfo.InvariantCulture), style.Foreground),
                    _ => ((info.CommandLine ?? (info.Arguments is { } arguments ? string.Join(' ', arguments) : null)) is { } command
                        ? TextWidth.Clean(command) : "—", PickerColors.Directory),
                };
                Draw(column.X, y + FirstRow, column.Right ? TextWidth.FitRight(value, column.Width) : TextWidth.Truncate(value, column.Width),
                    new Attribute(color, band, style.Style));
            }
        }

        return true;

        // The user of the line's process, with an ellipsis when not all that the line stands for have it.
        static string User(ProcessLine line, int width)
        {
            string user = line.Process.Info.User is { } name ? TextWidth.Clean(name) : "—";
            if (!line.UsersDiffer) return TextWidth.Truncate(user, width);
            string cut = TextWidth.Truncate(user, width - 1);
            return cut.EndsWith('…') ? cut : cut + "…";
        }

        void DrawName(Column column, int y, ProcessLine line, bool marked, Attribute style, Attribute normalStyle, Attribute? terminal)
        {
            bool tree = _view != ProcessView.Flat && !Filtered;
            string mark = line.Expanded switch { true => "▾ ", false => "▸ ", _ => tree ? "  " : "" };
            string prefix = new string(' ', 2 * line.Depth) + mark;
            string count = line.Kind switch
            {
                LineKind.Process => line.IsApp || line.Expanded == false ? $" ({line.Children + 1})" : "",
                LineKind.Wsl => line.Expanded == false && line.Children > 0 ? $" ({line.Children + 1})" : "",
                _ => line.Expanded == false ? $" ({line.Children})" : "",
            };
            string ports = Ports(line.Ports);
            // Without the lines of the distros, a process of one says where it runs.
            string system = tree || line.Process.Key.System.Length == 0 ? "" : $" [{line.Process.Key.System}]";
            string state = line.Distro is { State: not WslState.Current } distro ? Separator + State(distro) : "";
            // The title gives way, so that what follows it stays in sight.
            int room = Math.Max(1, column.Width - TextWidth.Columns(prefix) - TextWidth.Columns(system) - TextWidth.Columns(count)
                - TextWidth.Columns(ports));
            bool group = line.IsApp || line.Kind == LineKind.Distro || line.Kind == LineKind.Wsl && line.Expanded is not null;
            var name = group ? PickerColors.FolderName(normalStyle.Background, terminal) : PickerColors.Name(normalStyle.Background, terminal);
            var named = new Attribute(name, style.Background, style.Style);

            int x = column.X, end = column.X + column.Width;
            void Piece(string text, Attribute attribute)
            {
                if (x >= end || text.Length == 0) return;
                string cut = TextWidth.Truncate(text, end - x);
                Draw(x, y, cut, attribute);
                x += TextWidth.Columns(cut);
            }

            Piece(prefix, style);
            Piece(TextWidth.Truncate(TextWidth.Clean(line.Process.Title), room), ListRowStyle.Name(false, marked, style.Background, style.Style, name));
            Piece(system, style);
            Piece(state, style);
            Piece(count, named);
            Piece(ports, new Attribute(PickerColors.Count(style.Background, terminal), style.Background, style.Style));
        }
    }
}
