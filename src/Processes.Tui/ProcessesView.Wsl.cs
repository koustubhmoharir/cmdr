using Processes.Core;
using Shared.Tui;

namespace Processes.Tui;

public sealed partial class ProcessesView
{
    // The running distros, or null where there is no WSL to show.
    private IReadOnlyList<WslDistro>? _distros;

    // One tracker for each distro that is read. One that was not read for a while starts anew.
    private readonly Dictionary<string, ProcessTracker> _trackers = [];

    /// <summary>The key of the process of the virtual machine of WSL, which is the line of WSL, or null when the list has none.</summary>
    public ProcessKey? VirtualMachine { get; private set; }

    /// <summary>The figures of a line that is no process are to be shown: a title and a text.</summary>
    public event Action<string, StyledText>? TextRequested;

    /// <summary>The user asks to shut down a distro, or all of WSL when it is null.</summary>
    public event Action<string?>? ShutDownRequested;

    /// <summary>Shows what the distros are now, beside the processes of the last read of this system.</summary>
    public void UpdateDistros(IReadOnlyList<WslDistro> distros)
    {
        if (_snapshot is null) return;
        _distros = distros;
        Show(keep: !_sortAnew && Held);
    }

    private WslDistro? Distro(string name) => _distros?.FirstOrDefault(distro => distro.Name == name);

    // A process of a distro that is listed and not read at the moment can be there again with the next read of its distro.
    private bool Waiting(ProcessKey key) => key.System.Length > 0 && Distro(key.System) is { State: not WslState.Current };

    // The rows of this system, followed by those of the distros that are read.
    private void Combine()
    {
        var guests = new List<ProcessRow>();
        var read = _distros?.Where(distro => distro is { State: WslState.Current, Snapshot: not null }).ToList() ?? [];
        foreach (string gone in _trackers.Keys.Where(name => !read.Exists(distro => distro.Name == name)).ToList())
            _trackers.Remove(gone);
        foreach (var distro in read)
        {
            if (!_trackers.TryGetValue(distro.Name, out var tracker)) _trackers[distro.Name] = tracker = new();
            // The shares of a distro's processes are of the whole machine, as those of Windows are.
            guests.AddRange(tracker.Update(distro.Snapshot!, _snapshot!.Processors));
        }

        VirtualMachine = _distros is null ? null
            : WslRules.VirtualMachine([.. _own.Where(row => !row.Ended).Select(row => row.Info)], _distros.Count > 0)?.Key;
        _rows = VirtualMachine is null || guests.Count == 0 ? _own : [.. _own, .. guests];
    }

    // WSL is one app, and each distro has its own.
    private int CountApps(IReadOnlyList<ProcessRow> live) => (VirtualMachine is null ? 0 : 1) + live.Where(row => row.Key != VirtualMachine)
        .GroupBy(row => row.Key.System)
        .Sum(system => ProcessList.Build([.. system],
            new(ProcessView.Apps, _sort, _descending, "", new HashSet<ProcessKey>(), null)).Count);

    // Why a line cannot be marked or ended, or null for a process that can.
    private string? NotAProcess(ProcessKey key)
    {
        string? name = key == ProcessList.CacheKey || key == VirtualMachine ? ProcessList.WslTitle : key.Pid < 0 ? key.System : null;
        return name is null ? null : $"{name} is not ended like a process. Shut it down from the F10 menu.";
    }

    // The row of a process as its line shows it, for what is done with it.
    private ProcessRow Named(ProcessRow row) => row.Key == VirtualMachine ? row with { Title = ProcessList.WslTitle } : row;

    private static string State(WslDistro distro) => distro.State switch
    {
        WslState.Reading => "reading…",
        WslState.Idle => "idle, not read",
        WslState.Failed => $"cannot be read · {TextWidth.Clean(distro.Error ?? "")}",
        _ => "read",
    };

    private void RequestFigures(ProcessLine line)
    {
        string title = TextWidth.Clean(line.Process.Title);
        if (line.Kind == LineKind.Cache)
        {
            if (_own.FirstOrDefault(row => row.Key == VirtualMachine)?.Info.Resident is not { } machine) return;
            long processes = _rows.Where(row => !row.Ended && row.Key.System.Length > 0).Sum(row => row.Info.Memory);
            // The values are in one column, at the width of the longest label.
            var figures = new StyledTextBuilder()
                .Add("Working set of WSL".PadRight(42), TextTone.Label).Add(ProcessFormat.Size(machine), TextTone.Size(machine)).Add("\n")
                .Add("Private memory of the distros' processes  ", TextTone.Label).Add(ProcessFormat.Size(processes), TextTone.Size(processes)).Add("\n")
                .Add("Linux cache and system".PadRight(42), TextTone.Label).Add(ProcessFormat.Size(line.Memory), TextTone.Size(line.Memory));
            TextRequested?.Invoke(title, figures.Build());
            return;
        }

        if (Distro(line.Process.Key.System) is not { } distro)
        {
            Status($"{title} is no longer running.", true);
            return;
        }

        StyledText text = distro is { State: WslState.Current, Snapshot: { } snapshot }
            ? SystemDetailsText.Build(snapshot, [.. _rows.Where(row => row.Key.System == distro.Name)], windows: false)
            : distro.State == WslState.Failed
                ? new StyledTextBuilder().Add("State", TextTone.Label).Add("  cannot be read", TextTone.Error)
                    .Add($"\n\n{TextWidth.Clean(distro.Error ?? "")}\n\nF5 tries again.").Build()
                : new StyledTextBuilder().Add("State", TextTone.Label).Add("  " + State(distro)).Build();
        TextRequested?.Invoke(title, text);
    }

    // What the details of the virtual machine say of each distro.
    private StyledText DistroLines()
    {
        var text = new StyledTextBuilder();
        foreach (var distro in _distros ?? [])
        {
            int processes = _rows.Count(row => !row.Ended && row.Key.System == distro.Name);
            string state = distro.State != WslState.Current ? State(distro) : processes == 1 ? "1 process" : $"{processes} processes";
            text.Add("\n").Add("Distro".PadRight(16), TextTone.Label).Add(TextWidth.Clean(distro.Name), TextTone.Name).Add(" · ")
                .Add(state, distro.State == WslState.Failed ? TextTone.Error : null);
        }

        // The lines are after a line break of their own, as they always were.
        return text.Length == 0 ? StyledText.Plain("") : new StyledTextBuilder().Add("\n").Add(text.Build()).Build();
    }

    // The menu of a distro and of the cache.
    private List<PaletteCommand> GroupCommands(ProcessLine line)
    {
        var id = LineId(line);
        var commands = new List<PaletteCommand>
        {
            new("Details", () =>
            {
                int at = IndexOf(other => LineId(other) == id);
                if (at >= 0) RequestFigures(_lines[at]);
                else Status($"{TextWidth.Clean(line.Process.Title)} is no longer listed.", true);
            }, "Enter"),
        };
        if (line.Expanded is { } expanded) commands.Add(ExpandCommand(id, expanded));
        string? distro = line.Kind == LineKind.Distro ? line.Process.Key.System : null;
        commands.Add(new($"Shut down {distro ?? ProcessList.WslTitle}…", () =>
        {
            if (distro is null || Distro(distro) is not null) ShutDownRequested?.Invoke(distro);
            else Status($"{distro} is no longer running.", true);
        }));
        return commands;
    }

    private PaletteCommand ExpandCommand((ProcessKey, bool) id, bool expanded) => new(expanded ? "Collapse" : "Expand", () =>
    {
        int at = IndexOf(other => LineId(other) == id);
        if (at >= 0) { MoveTo(at); Toggle(_lines[at]); }
    }, expanded ? "←" : "→");
}
