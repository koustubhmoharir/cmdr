using Processes.Core;
using Shared.Tui;

namespace Processes.Tui;

public sealed partial class ProcessesView
{
    private const int Gap = 2;
    private const int CommandWidth = 20;
    private const int SortedCommandWidth = 10;

    // The full heading of the working set, when there is room for it.
    private const int WorkingSetWidth = 13;

    private readonly Dictionary<ProcessSort, bool> _choices = [];
    private HashSet<ProcessSort> _present = Present([]);

    /// <summary>The columns that the user has turned on or off. The others are as <see cref="ProcessColumns.ShownByDefault"/> says.</summary>
    public IReadOnlyDictionary<ProcessSort, bool> ColumnChoices
    {
        get => _choices;
        set
        {
            _choices.Clear();
            foreach (var (column, on) in value) _choices[column] = on;
            Redraw();
        }
    }

    /// <summary>The user turned a column on or off.</summary>
    public event Action<ProcessSort, bool>? ColumnChosen;

    // The same columns for drawing and hit testing.
    internal readonly record struct Column(ProcessSort Id, string Name, int X, int Width, bool Right = false);

    private static HashSet<ProcessSort> Present(IReadOnlyList<ProcessRow> rows) =>
        [.. ProcessColumns.Screen.Where(column => ProcessColumns.Has(column, rows))];

    private bool IsOn(ProcessSort column) =>
        column == ProcessSort.Name || _choices.GetValueOrDefault(column, ProcessColumns.ShownByDefault(column));

    // Name, CPU, private memory and the sorted column stay. The others are added by importance until one does not fit.
    internal IReadOnlyList<Column> Columns()
    {
        int width = Viewport.Width;
        int name = Math.Clamp(width * 40 / 100, 20, 48);
        var on = ProcessColumns.Importance.Where(column => _present.Contains(column) && IsOn(column)).ToList();
        var kept = on.Where(column => column is ProcessSort.Name or ProcessSort.Cpu or ProcessSort.Memory || column == _sort).ToHashSet();

        int Need(ProcessSort column, int command) => Gap + (column == ProcessSort.Command ? command : ProcessColumns.Width(column));

        int used = 2 + name + kept.Where(column => column != ProcessSort.Name).Sum(column => Need(column, SortedCommandWidth));
        // In a very narrow view the name gives way to them.
        if (used > width)
        {
            int cut = Math.Min(used - width, name - 10);
            name -= cut;
            used -= cut;
        }
        else
        {
            foreach (var column in on.Where(column => !kept.Contains(column)))
            {
                int need = Need(column, CommandWidth);
                if (used + need > width) break;
                used += need;
                kept.Add(column);
            }
        }

        bool wide = _windows && kept.Contains(ProcessSort.Resident)
            && used + WorkingSetWidth - ProcessColumns.Width(ProcessSort.Resident) <= width;

        var columns = new List<Column> { new(ProcessSort.Name, "Name", 2, name) };
        int x = 2 + name + Gap;
        foreach (var column in ProcessColumns.Screen.Skip(1).Where(kept.Contains))
        {
            string heading = ProcessColumns.Name(column, _windows);
            int own = ProcessColumns.Width(column);
            if (column == ProcessSort.Command) own = Math.Max(1, width - x);
            else if (column == ProcessSort.Resident && _windows)
            {
                if (wide) own = WorkingSetWidth;
                else heading = "Work set";
            }

            columns.Add(new(column, heading, x, own, ProcessColumns.Right(column)));
            x += own + Gap;
        }

        return columns;
    }

    internal IReadOnlyList<PaletteCommand> SortCommands() =>
    [
        .. ProcessColumns.Screen.Where(column => column == _sort || _present.Contains(column)).Select(column => new PaletteCommand(
            $"{(column == _sort ? "●" : " ")} {ProcessColumns.Name(column, _windows)}", () => Sort(column),
            column != _sort ? "" : _descending ? "↓" : "↑")),
    ];

    internal IReadOnlyList<PaletteCommand> ColumnCommands()
    {
        var shown = Columns().Select(column => column.Id).ToHashSet();
        return
        [
            .. ProcessColumns.Screen.Where(column => column != ProcessSort.Name && _present.Contains(column)).Select(column => new PaletteCommand(
                $"{(IsOn(column) ? "●" : " ")} {ProcessColumns.Name(column, _windows)}", () => ChooseColumn(column, !IsOn(column)),
                IsOn(column) && !shown.Contains(column) ? "no space" : "")),
        ];
    }

    private void ChooseColumn(ProcessSort column, bool on)
    {
        _choices[column] = on;
        Redraw();
        ColumnChosen?.Invoke(column, on);
    }

    private void ShowColumnsMenu() => CommandPalette.ShowContext(_app, Cell(0, HeadingRow), ColumnCommands());
}
