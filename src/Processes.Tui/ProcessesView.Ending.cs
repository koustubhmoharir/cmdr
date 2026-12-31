using Processes.Core;

namespace Processes.Tui;

public sealed partial class ProcessesView
{
    // A mark belongs to a process, not to a row. An app line marks its first process.
    private readonly HashSet<ProcessKey> _marked = [];

    /// <summary>The user asks to end these processes, politely or by force. Those below them are for the receiver to find.</summary>
    public event Action<IReadOnlyList<ProcessRow>, bool>? EndRequested;

    /// <summary>The processes of the last read, with those that ended a moment ago.</summary>
    public IReadOnlyList<ProcessRow> Rows => _rows;

    internal IReadOnlySet<ProcessKey> Marked => _marked;

    // An ended process loses its mark. One of a distro that is not read keeps it.
    private void DropEndedMarks()
    {
        var live = _rows.Where(row => !row.Ended).Select(row => row.Key).ToHashSet();
        _marked.RemoveWhere(key => key == VirtualMachine || !live.Contains(key) && !Waiting(key));
    }

    private void ToggleMark()
    {
        if (Selected is not { } row) return;
        if (NotAProcess(row.Key) is { } refusal)
        {
            Status(refusal);
            return;
        }

        if (!row.Ended && !_marked.Remove(row.Key)) _marked.Add(row.Key);
        MoveTo(_index + 1);
    }

    private void ClearMarks()
    {
        _marked.Clear();
        Redraw();
    }

    // The marked processes, else the one given.
    private void RequestEnd(ProcessKey? current, bool force)
    {
        var chosen = _rows.Where(row => !row.Ended && _marked.Contains(row.Key)).ToList();
        if (chosen.Count == 0)
        {
            // Another process is not ended in place of the marked ones.
            if (_marked.Count > 0)
            {
                Status("The marked processes are in a distro that is not read at the moment.");
                return;
            }

            if (current is not { } key) return;
            if (NotAProcess(key) is { } refusal)
            {
                Status(refusal);
                return;
            }

            if (Find(key) is not { Ended: false } row)
            {
                Status($"The process {key.Pid} has ended.", true);
                return;
            }

            chosen.Add(row);
        }

        EndRequested?.Invoke(chosen, force);
    }
}
