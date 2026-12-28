using System.Diagnostics;
using Processes.Core;
using Processes.Tui;
using Services.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Termex;

internal sealed class ProcessesSession : ToolSession
{
    private const int ShownNames = 8;
    private static readonly TimeSpan PoliteWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PoliteCheck = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FirstInterval = TimeSpan.FromMilliseconds(500);

    private readonly ProcessesView _list;

    // A cancelled read can still be running, and the source takes one at a time.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _scan, _details;
    private object? _timer;
    private int _reads;
    private bool _again;
    private readonly CancellationTokenSource _life = new();
    private bool _pending;

    // Processes that were asked to end politely, to be looked at again after the wait.
    private sealed record Reminder(IReadOnlySet<ProcessKey> Keys, long At);

    private Reminder? _reminder;
    private IReadOnlyDictionary<ProcessKey, string> _awaited = new Dictionary<ProcessKey, string>();
    private object? _reminderTimer;

    public ProcessesSession(Workspace host) : base(host)
    {
        _list = new(host.App, host.ProcessClock);
        _list.EndRequested += RequestEnd;
        _list.RefreshRequested += () => Read(everything: true);
        _list.DetailsRequested += ShowDetails;
        _list.FolderRequested += host.ShowFolder;
    }

    public override View View => _list;
    public override string Path => "Processes";
    protected override bool ElevatesByUac => false;

    public override void Activate()
    {
        if (_timer is null && _scan is null) _reads = 0;
        Read(everything: false);
    }

    public override void Deactivate()
    {
        RemoveTimer();
        DropReminder();
        Cancel(ref _scan);
        Cancel(ref _details);
        _again = false;
    }

    private static void Cancel(ref CancellationTokenSource? source)
    {
        source?.Cancel();
        source?.Dispose();
        source = null;
    }

    private void RemoveTimer()
    {
        if (_timer != null) Host.App.RemoveTimeout(_timer);
        _timer = null;
    }

    private void Read(bool everything)
    {
        if (Disposed || Host.Active != this) return;
        if (_scan != null)
        {
            // Read once more after the one that runs.
            _again |= everything;
            return;
        }

        RemoveTimer();
        var scan = _scan = new CancellationTokenSource();
        var ct = scan.Token;
        // Only a read that starts after the wait tells what is still running.
        var reminder = _reminder is { } waiting && Waited(waiting) ? waiting : null;
        var source = Host.ProcessSource;
        _ = Task.Run(async () =>
        {
            ProcessSnapshot? snapshot = null;
            string? error = null;
            try
            {
                await _gate.WaitAsync(ct);
                try { snapshot = source.Read(everything, ct); }
                finally { _gate.Release(); }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { error = ex.Message; }
            if (ct.IsCancellationRequested) return;
            Host.App.Invoke(() =>
            {
                if (_scan != scan) return;
                _scan = null;
                scan.Dispose();
                if (snapshot == null) _list.Status($"{ProcessesView.StaleStatus} · {error}", true);
                else _list.Update(snapshot);
                if (reminder != null && reminder == _reminder)
                {
                    DropReminder();
                    if (snapshot != null) Remind(reminder.Keys);
                }
                _reads++;
                if (_again)
                {
                    _again = false;
                    Read(everything: true);
                }
                else _timer = Host.App.AddTimeout(_reads < 2 ? FirstInterval : Interval, () =>
                {
                    _timer = null;
                    Read(everything: false);
                    return false;
                });
            });
        });
    }

    // The exact processes that are ended are those of the list as it is now: nothing that appears during the question.
    private void RequestEnd(IReadOnlyList<ProcessRow> chosen, bool force)
    {
        if (Disposed || Host.Active != this) return;
        if (_pending) { _list.Status("Wait for the current process request to finish."); return; }
        var keys = chosen.Select(row => row.Key).Where(key => key.Pid != 1).ToHashSet();
        if (keys.Count == 0) { _list.Status("The first process of the system cannot be ended here.", true); return; }
        var rows = _list.Rows;
        var targets = ProcessList.Descendants(rows, keys);
        var picked = targets.Where(row => keys.Contains(row.Key)).ToList();
        if (picked.Count == 0) return;
        // The user does something else about them, so there is nothing to remind of.
        if (_reminder is { } reminder && targets.Any(row => reminder.Keys.Contains(row.Key))) DropReminder();

        int others = targets.Count - picked.Count;
        string verb = force ? "Force to end" : "End", button = force ? "_Force" : "_End";
        var fields = new List<DialogField>();
        if (picked.Count == 1)
        {
            string started = others switch
            {
                0 => "",
                1 => " and the process it started",
                _ => $" and the {others} processes it started",
            };
            fields.Add(new("", $"{verb} {Named(picked[0])}{started}?"));
        }
        else
        {
            string started = others switch
            {
                0 => "",
                1 => " and the process they started",
                _ => $" and the {others} they started",
            };
            fields.Add(new("", $"{verb} {picked.Count} processes{started}?"));
            fields.AddRange(picked.Take(ShownNames).Select(row => new DialogField("", Named(row))));
            if (picked.Count > ShownNames) fields.Add(new("", $"and {picked.Count - ShownNames} more"));
        }

        var owners = targets.Select(row => row.Info.User).OfType<string>().Where(user => user != Environment.UserName)
            .Distinct(StringComparer.Ordinal).Select(TextWidth.Clean).ToList();
        if (owners.Count > 0) fields.Add(new("", $"Owner: {string.Join(", ", owners)}"));
        if (force) fields.Add(new("", $"{(targets.Count == 1 ? "It gets" : "They get")} no chance to save {(targets.Count == 1 ? "its" : "their")} work."));
        if (TermexWarning(rows, targets) is { } warning) fields.Add(new("", warning, FieldKind.Warning));

        string[] choices = others == 0
            ? [button, "_Cancel"]
            : [$"{button} all {targets.Count}", picked.Count == 1 ? "_Only this one" : $"_Only the {picked.Count} chosen", "_Cancel"];
        // What termex runs in goes last, and termex after it, or it would not get to the others.
        var chain = TermexChain(rows);
        var all = targets.OrderBy(row => row.Key.Pid == Environment.ProcessId ? 2 : chain.Contains(row.Key) ? 1 : 0).Select(row => row.Key).ToList();
        var only = all.Where(keys.Contains).ToList();
        var titles = targets.ToDictionary(row => row.Key, row => TextWidth.Clean(row.Title));
        Confirm.Choose(Host.App, View, verb, fields, choices, choice =>
        {
            if (choice == 0) End(all, titles, force);
            else if (choice == 1 && others > 0) End(only, titles, force);
        });
    }

    private static string Named(ProcessRow row) => $"{TextWidth.Clean(row.Title)} (PID {row.Key.Pid})";

    // Termex and the processes it runs in.
    private static HashSet<ProcessKey> TermexChain(IReadOnlyList<ProcessRow> rows)
    {
        var chain = new HashSet<ProcessKey>();
        var at = rows.FirstOrDefault(row => !row.Ended && row.Key.System.Length == 0 && row.Key.Pid == Environment.ProcessId);
        while (at != null && chain.Add(at.Key))
        {
            var child = at;
            at = rows.FirstOrDefault(row => !row.Ended && row.Key.System == child.Key.System && row.Key.Pid == child.Info.ParentPid
                && row.Key.Started <= child.Key.Started);
        }

        return chain;
    }

    private static string? TermexWarning(IReadOnlyList<ProcessRow> rows, IReadOnlyList<ProcessRow> targets)
    {
        var chain = TermexChain(rows);
        // Parents come first, so this is the highest of them.
        if (targets.FirstOrDefault(row => chain.Contains(row.Key)) is not { } hit) return null;
        return hit.Key.Pid == Environment.ProcessId
            ? $"Termex itself (PID {hit.Key.Pid}) is among them and ends."
            : $"Termex runs inside {Named(hit)} and ends with it.";
    }

    private void End(IReadOnlyList<ProcessKey> keys, IReadOnlyDictionary<ProcessKey, string> titles, bool force)
    {
        if (Disposed || _pending || Host.Active != this) return;
        _pending = true;
        var ender = Host.ProcessEnder;
        var ct = _life.Token;
        Background(() => ender.EndAsync(keys, force, ct), results => Ended(results, titles, force), Failed);
    }

    // Runs work off the UI thread and gives its outcome back on it.
    private void Background<T>(Func<Task<T>> work, Action<T> done, Action<string> failed)
    {
        var ct = _life.Token;
        _ = Task.Run(async () =>
        {
            T result;
            try { result = await work(); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (!ct.IsCancellationRequested) Host.App.Invoke(() => { if (!Disposed) failed(ex.Message); });
                return;
            }

            if (!ct.IsCancellationRequested) Host.App.Invoke(() => { if (!Disposed) done(result); });
        });
    }

    private void Failed(string message)
    {
        _pending = false;
        _list.Status($"Cannot end the processes · {message}", true);
        Read(everything: true);
    }

    // One question for all that were refused, then sudo without a password, and only then the terminal for one.
    private void Ended(IReadOnlyList<EndResult> results, IReadOnlyDictionary<ProcessKey, string> titles, bool force)
    {
        var denied = results.Where(result => result.Outcome == EndOutcome.Denied).Select(result => result.Key).ToList();
        if (denied.Count == 0)
        {
            Finish(results, titles, force);
            return;
        }

        OfferElevation($"End {Count(denied.Count)}", RunElevated);

        void RunElevated(bool yes)
        {
            if (!yes)
            {
                Finish(results, titles, force);
                return;
            }

            var run = Host.ProcessElevated;
            var ct = _life.Token;
            var command = LinuxProcessEnder.Elevated(denied, force, interactive: false);
            Background(() => run(command, ct), result => Elevated(result.Code, result.Output, result.Error), message =>
                Finish(results, titles, force, message));
        }

        void Elevated(int code, string output, string error)
        {
            var failure = LinuxCommands.Failure(code, error, sudo: true);
            if (failure.Outcome == Outcome.PasswordRequired)
            {
                // Only the exit code comes back from the terminal. The list tells the rest.
                int? exit = Prompt(LinuxProcessEnder.Elevated(denied, force, interactive: true));
                if (exit == 0) Finish(Merge(denied.Select(key => new EndResult(key, EndOutcome.Signalled, ""))), titles, force);
                else if (exit == null) Finish(results, titles, force, "Authentication unavailable. Retry in the Processes tab.");
                else Finish([.. results.Where(result => !denied.Contains(result.Key))], titles, force,
                    $"Sudo was cancelled, or not all were ended (exit {exit}).");
                return;
            }

            var answers = LinuxProcessEnder.ParseElevated(output, denied);
            // Without any answer the script did not run, and sudo says why.
            if (code != 0 && answers.All(answer => answer.Outcome == EndOutcome.Failed)) Finish(results, titles, force, failure.Message);
            else Finish(Merge(answers), titles, force);
        }

        IReadOnlyList<EndResult> Merge(IEnumerable<EndResult> answers)
        {
            var byKey = answers.ToDictionary(answer => answer.Key);
            return [.. results.Select(result => byKey.GetValueOrDefault(result.Key, result))];
        }
    }

    private static string Count(int processes) => processes == 1 ? "1 process" : $"{processes} processes";

    private void Finish(IReadOnlyList<EndResult> results, IReadOnlyDictionary<ProcessKey, string> titles, bool force, string? note = null)
    {
        _pending = false;
        int ended = results.Count(result => result.Outcome is EndOutcome.Signalled or EndOutcome.Gone);
        int refused = results.Count(result => result.Outcome == EndOutcome.Denied);
        int failed = results.Count(result => result.Outcome == EndOutcome.Failed);
        note ??= results.FirstOrDefault(result => result.Outcome == EndOutcome.Failed)?.Message;
        var parts = new List<string>();
        if (refused == 0 && failed == 0)
        {
            if (ended > 0) parts.Add($"Ended {Count(ended)}");
        }
        else
        {
            parts.Add($"{ended} ended");
            if (refused > 0) parts.Add($"{refused} refused");
            if (failed > 0) parts.Add($"{failed} failed");
        }

        string counts = string.Join(", ", parts);
        _list.Status(string.Join(" · ", new[] { counts, note }.Where(part => !string.IsNullOrEmpty(part))),
            refused > 0 || failed > 0 || note != null);

        var signalled = results.Where(result => result.Outcome == EndOutcome.Signalled).Select(result => result.Key).ToHashSet();
        if (!force && signalled.Count > 0) Await(signalled, titles);
        Read(everything: true);
    }

    private void Await(IReadOnlySet<ProcessKey> keys, IReadOnlyDictionary<ProcessKey, string> titles)
    {
        DropReminder();
        if (Host.Active != this) return;
        _awaited = titles;
        _reminder = new(keys, Host.ProcessClock.GetTimestamp());
        _reminderTimer = Host.App.AddTimeout(PoliteCheck, () =>
        {
            if (_reminder is { } reminder && Waited(reminder)) Read(everything: false);
            return true;
        });
    }

    private bool Waited(Reminder reminder) => Host.ProcessClock.GetElapsedTime(reminder.At) >= PoliteWait;

    private void DropReminder()
    {
        if (_reminderTimer != null) Host.App.RemoveTimeout(_reminderTimer);
        _reminderTimer = null;
        _reminder = null;
    }

    private void Remind(IReadOnlySet<ProcessKey> keys)
    {
        var running = _list.Rows.Where(row => !row.Ended && !row.Info.Exited && keys.Contains(row.Key)).ToList();
        if (running.Count == 0) return;
        _list.Status(running.Count == 1
            ? $"{_awaited[running[0].Key]} is still running. ⇧Del forces it to end."
            : $"{running.Count} processes are still running. ⇧Del forces them to end.");
    }

    private void ShowDetails(ProcessRow row)
    {
        if (row.Ended) { HasEnded(row); return; }
        if (_details != null) return;
        var read = _details = new CancellationTokenSource();
        var ct = read.Token;
        var source = Host.ProcessSource;
        _ = Task.Run(() =>
        {
            ProcessDetails? details = null;
            string? error = null;
            try { details = source.ReadDetails(row.Key, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { error = ex.Message; }
            if (ct.IsCancellationRequested) return;
            Host.App.Invoke(() =>
            {
                if (_details != read) return;
                _details = null;
                read.Dispose();
                if (error != null) { _list.Status($"Cannot read the details · {error}", true); return; }
                if (details == null || _list.DetailsText(row.Key, details) is not { } text) { HasEnded(row); return; }
                var dialog = new ValueDialog(Host.App, TextWidth.Clean(row.Title), text, Copy)
                {
                    // A title can contain the underscore that would mark a hot key.
                    HotKeySpecifier = new System.Text.Rune('\uffff'),
                };
                DialogScope.Show(Host.App, View, dialog, _ => { });
            });
        });
    }

    private void HasEnded(ProcessRow row) => _list.Status($"The process {row.Key.Pid} has ended.", true);

    private void Copy(string text)
    {
        Host.App.Driver?.WriteRaw(Osc52.Build(text));
        Host.App.Clipboard?.TrySetClipboardData(text);
    }

    public override void Dispose()
    {
        Deactivate();
        _life.Cancel();
        _life.Dispose();
        base.Dispose();
    }
}
