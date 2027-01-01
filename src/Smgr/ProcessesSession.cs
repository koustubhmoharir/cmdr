using System.Diagnostics;
using Processes.Core;
using Processes.Tui;
using Services.Core;
using Shared.Tui;
using Terminal.Gui.ViewBase;

namespace Smgr;

internal sealed class ProcessesSession : ElevatingSession, IEditorRunningWork
{
    private const int ShownNames = 8;
    // Longer than a restart of the shell can take.
    private static readonly TimeSpan RestartWait = TimeSpan.FromSeconds(15);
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
    // The restart of the shell that runs or ran last, which smgr does not quit during.
    private Task<ShellRestart>? _restart;

    // Processes that were asked to end politely, to be looked at again after the wait.
    private sealed class Reminder(IReadOnlySet<ProcessKey> keys, long at)
    {
        public IReadOnlySet<ProcessKey> Keys => keys;
        public long At => at;

        /// <summary>Those that no read has told about yet, and those that one has.</summary>
        public readonly HashSet<ProcessKey> Pending = [.. keys], Judged = [];

        /// <summary>When the wait was over, on the clock of the reads of the distros. Only a later read of one tells.</summary>
        public TimeSpan? Waited;
    }

    private Reminder? _reminder;
    private IReadOnlyDictionary<ProcessKey, string> _awaited = new Dictionary<ProcessKey, string>();
    private object? _reminderTimer;

    // The one process that is being read with sudo for the dialog of its details.
    private Action? _stopFull;

    private readonly IWslProcesses? _wsl;
    // Whether the list shows a read of this system since the tab was shown, which the distros are shown beside.
    private bool _listed;
    // While something is shut down no distro is read, as a new reader would start it again.
    private bool _shuttingDown;
    // One update of the distros waits for the UI thread at most.
    private int _wslChanged;

    public ProcessesSession(SmgrWindow host) : base(host)
    {
        _list = new(host.App, host.ProcessClock, host.ProcessesOnWindows) { ColumnChoices = host.ProcessColumns };
        _list.ColumnChosen += (column, on) =>
        {
            if (!host.SetProcessColumn(column, on))
                _list.Status("Could not save the columns to the settings file. They apply until smgr closes.", true);
        };
        _list.SystemDetailsRequested += ShowSystemDetails;
        _list.EndRequested += RequestEnd;
        _list.FolderRequested += folder => host.ShowInTermex(folder, _list, message => _list.Status(message, true));
        _list.RefreshRequested += () => Read(everything: true);
        _list.DetailsRequested += ShowDetails;
        _list.HostCommands = HostCommands;
        _list.TextRequested += ShowText;
        _list.ShutDownRequested += RequestShutDown;
        _wsl = host.WslProcesses;
        if (_wsl != null) _wsl.Changed += WslChanged;
    }

    public override View View => _list;
    public override string Path => "Processes";
    protected override bool ElevatesByUac => Host.ProcessesOnWindows;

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
        _stopFull?.Invoke();
        _again = false;
        _listed = false;
        _wsl?.Pause();
    }

    // With the rights of an administrator there is no mode to choose.
    private IEnumerable<PaletteCommand> HostCommands() => Host.Elevated
        ? []
        : [new(Host.ProcessesOnWindows ? "UAC mode" : "Sudo mode", () => ChooseSudoMode(_ => { })), .. Host.RestartCommands()];

    private static bool Withheld(ProcessInfo info) => info.CommandLine == null || info.User == null || info.Program == null;

    // True when sudo wanted a password and has it now, so that it is worth another try.
    private bool Authenticate(ProcessReaderException failure, out string message)
    {
        var result = LinuxCommands.Failure(failure.ExitCode ?? -1, failure.Error, sudo: true);
        message = failure.Message;
        if (result.Outcome != Outcome.PasswordRequired) return false;
        var validate = new ProcessStartInfo("/usr/bin/sudo") { UseShellExecute = false };
        validate.ArgumentList.Add("-v");
        int? code = Prompt(validate);
        message = code == null ? "Authentication unavailable." : "Authentication cancelled or unavailable.";
        return code == 0;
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
        // Only a read that starts after the wait tells what is still running. A distro's processes are told of by its own reads.
        var reminder = _reminder is { } waiting && Waited(waiting) ? waiting : null;
        IProcessSource source = Host.ProcessSource;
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
                IReadOnlyList<WslDistro>? distros = null;
                if (snapshot == null) _list.Status($"{ProcessesView.StaleStatus} · {error}", true);
                else
                {
                    if (_wsl != null)
                    {
                        if (!_shuttingDown) _wsl.Poll(everything, snapshot.Processes.Any(WslRules.IsVirtualMachine));
                        distros = _wsl.Latest;
                        _listed = true;
                    }

                    _list.Update(snapshot, distros);
                }

                if (reminder != null && reminder == _reminder)
                {
                    var own = reminder.Pending.Where(key => key.System.Length == 0).ToList();
                    Judge(reminder, own, tell: snapshot != null);
                }

                if (distros != null) JudgeDistros(distros);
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

    // Raised on any thread.
    private void WslChanged()
    {
        if (Interlocked.Exchange(ref _wslChanged, 1) == 0) Host.App.Invoke(ShowDistros);
    }

    private void ShowDistros()
    {
        Volatile.Write(ref _wslChanged, 0);
        if (Disposed || Host.Active != this || !_listed) return;
        var distros = _wsl!.Latest;
        _list.UpdateDistros(distros);
        JudgeDistros(distros);
    }

    // The exact processes that are ended are those of the list as it is now: nothing that appears during the question.
    private void RequestEnd(IReadOnlyList<ProcessRow> chosen, bool force)
    {
        if (Disposed || Host.Active != this) return;
        if (_pending) { _list.Status("Wait for the current process request to finish."); return; }
        bool windows = Host.ProcessesOnWindows;
        var keys = chosen.Select(row => row.Key).Where(key => !ProcessList.IsSpared(key, windows)).ToHashSet();
        if (keys.Count == 0)
        {
            _list.Status(!windows ? "The first process of the system cannot be ended here."
                : chosen.All(row => row.Key.System.Length > 0) ? "The first process of a distro cannot be ended here."
                : "Windows itself cannot be ended.", true);
            return;
        }

        var rows = _list.Rows;
        // The Explorer of the desktop is restarted when it is chosen, and is never ended, also not as something started.
        ProcessKey? shell = Host.DesktopShell?.Pid() is { } pid
            ? rows.FirstOrDefault(row => !row.Ended && row.Key.System.Length == 0 && row.Key.Pid == pid)?.Key
            : null;
        ProcessKey? restarted = shell is { } found && keys.Remove(found) ? found : null;
        var targets = ProcessList.Descendants(rows, keys, windows, shell, never: _list.VirtualMachine);
        var picked = targets.Where(row => keys.Contains(row.Key)).ToList();
        if (picked.Count == 0)
        {
            if (restarted is { } alone) AskToRestart(alone);
            return;
        }
        // The user does something else about them, so there is nothing to remind of.
        if (_reminder is { } reminder && targets.Any(row => reminder.Keys.Contains(row.Key))) DropReminder();

        // A program of Windows without a window cannot be asked to end.
        int unasked = 0;
        var asked = picked.Where(row => row.Key.System.Length == 0).Select(row => row.Key).ToList();
        if (windows && !force && asked.Count > 0 && Host.ProcessEnder is IWindowProcessEnder asker)
        {
            var windowed = asker.WithWindow(asked);
            unasked = asked.Count(key => !windowed.Contains(key));
        }

        bool onlyForced = unasked == picked.Count;
        string verb = force ? "Force to end" : "End";
        force |= onlyForced;
        string button = force ? "_Force" : "_End";

        int others = targets.Count - picked.Count;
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

        if (restarted != null) fields.Add(new("", "Explorer is restarted, not ended."));

        // No user of a distro is known to be the one of Windows, so each is named with its distro.
        var owners = targets.Where(row => row.Info.User is { } user && (row.Key.System.Length > 0 || !Own(user)))
            .Select(row => TextWidth.Clean(row.Info.User!) + In(row.Key)).Distinct(StringComparer.Ordinal).ToList();
        if (owners.Count > 0) fields.Add(new("", $"Owner: {string.Join(", ", owners)}"));
        if (onlyForced)
            fields.Add(new("", picked.Count == 1
                ? "It has no window that could be asked to close, so it is forced to end."
                : "They have no window that could be asked to close, so they are forced to end."));
        if (force) fields.Add(new("", $"{(targets.Count == 1 ? "It gets" : "They get")} no chance to save {(targets.Count == 1 ? "its" : "their")} work."));
        else if (unasked > 0)
            fields.Add(new("", unasked == 1
                ? "1 of them has no window and is not asked. Shift+Del forces it to end."
                : $"{unasked} of them have no window and are not asked. Shift+Del forces them to end."));
        if (SmgrWarning(rows, targets) is { } warning) fields.Add(new("", warning, FieldKind.Warning));

        string everything = $"{button} all {targets.Count}", chosenOnly = picked.Count == 1 ? "_Only this one" : $"_Only the {picked.Count} chosen";
        // Explorer started most of what the user runs, so all of that is not the first choice.
        bool chosenFirst = picked.Any(row => row.Key.System.Length == 0 && ProcessNames.StartsAllOfWindows(row.Info));
        string[] choices = others == 0 ? [button, "_Cancel"]
            : chosenFirst ? [chosenOnly, everything, "_Cancel"] : [everything, chosenOnly, "_Cancel"];
        // What smgr runs in goes last, and smgr after it, or it would not get to the others.
        var chain = SmgrChain(rows);
        var all = targets.OrderBy(row => row.Key.Pid == Environment.ProcessId ? 2 : chain.Contains(row.Key) ? 1 : 0).Select(row => row.Key).ToList();
        var only = all.Where(keys.Contains).ToList();
        var titles = targets.ToDictionary(row => row.Key, row => TextWidth.Clean(row.Title));
        Confirm.Choose(Host.App, View, verb, fields, choices, choice =>
        {
            if (choice is null || choice == choices.Length - 1) return;
            End(others == 0 || choice == (chosenFirst ? 1 : 0) ? all : only, new(keys, titles, force, restarted));
        });
    }

    private void AskToRestart(ProcessKey shell) =>
        Confirm.Choose(Host.App, View, "Restart",
            [
                new("", $"Restart Explorer (PID {shell.Pid})?"),
                new("", "The desktop and the taskbar go away for a moment, and its folder windows close."),
            ],
            ["_Restart", "_Cancel"], choice =>
            {
                if (choice != 0 || Disposed || _pending || Host.Active != this) return;
                _pending = true;
                RestartShell(shell, "", null, failed: false, () => Read(everything: true));
            });

    // Restarts the shell and reports it behind what became of the other processes of the request.
    private void RestartShell(ProcessKey key, string counts, string? note, bool failed, Action then)
    {
        var shell = Host.DesktopShell!;
        var ct = _life.Token;
        var restart = _restart = Task.Run(() => shell.RestartAsync(key, ct));
        Background(() => restart, result =>
        {
            Report(counts, note, result.Outcome == ShellOutcome.Restarted ? "Explorer was restarted." : result.Message,
                failed || result.Outcome != ShellOutcome.Restarted);
            then();
        }, message =>
        {
            Report(counts, note, $"Cannot restart Explorer · {message}", failed: true);
            then();
        });
    }

    // Ends the request.
    private void Report(string counts, string? note, string? restart, bool failed)
    {
        _pending = false;
        _list.Status(TextWidth.Clean(string.Join(" · ", new[] { counts, note, restart }.Where(part => !string.IsNullOrEmpty(part)))), failed);
    }

    public bool AskToClose(string title) => true;

    // A restart is not cancelled: smgr waits for it, so that the desktop is there when it has gone.
    public bool FinishClose()
    {
        try
        {
            if (_restart?.Wait(RestartWait) != false) return true;
        }
        catch (AggregateException)
        {
            return true;
        }

        _list.Status("Explorer is still being restarted.", true);
        return false;
    }

    public void CancelClose()
    {
    }

    // Windows compares names without case, and shows a user as domain and name where the domain is not this computer.
    private bool Own(string user) => Host.ProcessesOnWindows
        ? user.Equals(Host.ProcessUser, StringComparison.OrdinalIgnoreCase)
        : user == Environment.UserName;

    private static string Named(ProcessRow row) => $"{TextWidth.Clean(row.Title)} (PID {row.Key.Pid}{In(row.Key)})";

    private static string In(ProcessKey key) => key.System.Length == 0 ? "" : $" in {key.System}";

    // Smgr and the processes it runs in.
    private static HashSet<ProcessKey> SmgrChain(IReadOnlyList<ProcessRow> rows)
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

    private static string? SmgrWarning(IReadOnlyList<ProcessRow> rows, IReadOnlyList<ProcessRow> targets)
    {
        var chain = SmgrChain(rows);
        // Parents come first, so this is the highest of them.
        if (targets.FirstOrDefault(row => chain.Contains(row.Key)) is not { } hit) return null;
        return hit.Key.Pid == Environment.ProcessId
            ? $"Smgr itself (PID {hit.Key.Pid}) is among them and ends."
            : $"Smgr runs inside {Named(hit)} and ends with it.";
    }

    // What one request was for, which its outcome needs: the chosen among the processes, and how they are named.
    // Shell is the one to restart after the others have been ended.
    private sealed record Ending(IReadOnlySet<ProcessKey> Chosen, IReadOnlyDictionary<ProcessKey, string> Titles, bool Force, ProcessKey? Shell);

    private void End(IReadOnlyList<ProcessKey> keys, Ending request)
    {
        if (Disposed || _pending || Host.Active != this) return;
        _pending = true;
        var ender = Host.ProcessEnder;
        if (keys.Any(key => key.System.Length > 0) && Host.Wsl is { } wsl) ender = new WslProcessEnder(wsl, ender);
        var ct = _life.Token;
        Background(() => ender.EndAsync(keys, request.Force, ct), results => Ended(results, request), message => Failed(message, request));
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

    private void Failed(string message, Ending request)
    {
        string text = $"Cannot end the processes · {message}";
        if (request.Shell is { } shell) RestartShell(shell, "", text, failed: true, () => Read(everything: true));
        else
        {
            Report("", text, null, failed: true);
            Read(everything: true);
        }
    }

    // One question for all that were refused, then sudo without a password, and only then the terminal for one.
    private void Ended(IReadOnlyList<EndResult> results, Ending request)
    {
        bool force = request.Force;
        // A distro's processes are ended as root, so there are no more rights to offer for them.
        var denied = results.Where(result => result.Outcome == EndOutcome.Denied && result.Key.System.Length == 0)
            .Select(result => result.Key).ToList();
        if (denied.Count == 0)
        {
            Finish(results, request);
            return;
        }

        OfferElevation($"End {Count(denied.Count)}", Host.ProcessesOnWindows ? RunAsAdministrator : RunElevated);

        void RunAsAdministrator(bool yes)
        {
            if (!yes)
            {
                Finish(results, request);
                return;
            }

            var run = Host.ProcessAdministrator;
            var ct = _life.Token;
            Background(async () => ElevatedFormat.ReadEnds(await run(force ? "force" : "end", denied, ct), denied),
                answers => Finish(Merge(answers), request), message => Finish(results, request, message));
        }

        void RunElevated(bool yes)
        {
            if (!yes)
            {
                Finish(results, request);
                return;
            }

            var run = Host.ProcessElevated;
            var ct = _life.Token;
            var command = LinuxProcessEnder.Elevated(denied, force, interactive: false);
            Background(() => run(command, ct), result => Elevated(result.Code, result.Output, result.Error), message =>
                Finish(results, request, message));
        }

        void Elevated(int code, string output, string error)
        {
            var failure = LinuxCommands.Failure(code, error, sudo: true);
            if (failure.Outcome == Outcome.PasswordRequired)
            {
                // Only the exit code comes back from the terminal. The list tells the rest.
                int? exit = Prompt(LinuxProcessEnder.Elevated(denied, force, interactive: true));
                if (exit == 0) Finish(Merge(denied.Select(key => new EndResult(key, EndOutcome.Signalled, ""))), request);
                else if (exit == null) Finish(results, request, "Authentication unavailable. Retry in the Processes tab.");
                else Finish([.. results.Where(result => !denied.Contains(result.Key))], request,
                    $"Sudo was cancelled, or not all were ended (exit {exit}).");
                return;
            }

            var answers = LinuxProcessEnder.ParseElevated(output, denied);
            // Without any answer the script did not run, and sudo says why.
            if (code != 0 && answers.All(answer => answer.Outcome == EndOutcome.Failed)) Finish(results, request, failure.Message);
            else Finish(Merge(answers), request);
        }

        IReadOnlyList<EndResult> Merge(IEnumerable<EndResult> answers)
        {
            var byKey = answers.ToDictionary(answer => answer.Key);
            return [.. results.Select(result => byKey.GetValueOrDefault(result.Key, result))];
        }
    }

    private static string Count(int processes) => processes == 1 ? "1 process" : $"{processes} processes";

    private void Finish(IReadOnlyList<EndResult> results, Ending request, string? note = null)
    {
        int ended = results.Count(result => result.Outcome is EndOutcome.Signalled or EndOutcome.Gone);
        note ??= results.FirstOrDefault(result => result.Outcome == EndOutcome.Failed)?.Message;
        var rest = new (EndOutcome Outcome, string Words)[]
            {
                (EndOutcome.Denied, "refused"), (EndOutcome.Protected, "protected by Windows"),
                (EndOutcome.NoWindow, "without a window"), (EndOutcome.Failed, "failed"),
            }
            .Select(kind => (Count: results.Count(result => result.Outcome == kind.Outcome), kind.Words))
            .Where(kind => kind.Count > 0).Select(kind => $"{kind.Count} {kind.Words}").ToList();
        string counts = rest.Count > 0 ? string.Join(", ", rest.Prepend($"{ended} ended"))
            : ended > 0 ? $"Ended {Count(ended)}" : "";
        bool failed = rest.Count > 0 || note != null;
        if (request.Shell is { } shell) RestartShell(shell, counts, note, failed, () => Watch(results, request));
        else
        {
            Report(counts, note, null, failed);
            Watch(results, request);
        }
    }

    // Looks again at what was asked to end, and reads the list.
    private void Watch(IReadOnlyList<EndResult> results, Ending request)
    {
        var signalled = results.Where(result => result.Outcome == EndOutcome.Signalled).Select(result => result.Key).ToHashSet();
        if (!request.Force && signalled.Count > 0)
        {
            // What was started is not asked without a window, as a program usually ends its own. It is looked at again too.
            signalled.UnionWith(results.Where(result => result.Outcome == EndOutcome.NoWindow && !request.Chosen.Contains(result.Key))
                .Select(result => result.Key));
            Await(signalled, request.Titles);
        }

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
            if (_reminder is not { } reminder || !Waited(reminder)) return true;
            bool now = reminder.Waited == null && _wsl != null;
            if (now) reminder.Waited = _wsl!.Now;
            // A read of this system also starts those of the distros.
            if (now || reminder.Pending.Any(key => key.System.Length == 0)) Read(everything: false);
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

    // A distro that is read since the wait was over tells of its processes. One that is idle or gone has nothing to tell of them.
    private void JudgeDistros(IReadOnlyList<WslDistro> distros)
    {
        if (_reminder is not { Waited: { } waited } reminder) return;
        var told = new List<ProcessKey>();
        var silent = new List<ProcessKey>();
        foreach (var key in reminder.Pending.Where(key => key.System.Length > 0))
        {
            var distro = distros.FirstOrDefault(other => other.Name == key.System);
            if (distro is null || distro.State == WslState.Idle) silent.Add(key);
            else if (distro is { State: WslState.Current, Snapshot: { } read } && read.At >= waited) told.Add(key);
        }

        Judge(reminder, silent, tell: false);
        if (reminder == _reminder) Judge(reminder, told, tell: true);
    }

    // Takes what is now told of, and reminds of what is still running. The reminder goes when all is told.
    private void Judge(Reminder reminder, IReadOnlyList<ProcessKey> keys, bool tell)
    {
        reminder.Pending.ExceptWith(keys);
        if (tell)
        {
            reminder.Judged.UnionWith(keys);
            Remind(reminder.Judged, keys);
        }

        if (reminder.Pending.Count == 0) DropReminder();
    }

    // Says what is still running of all that was told of, when some of the new is.
    private void Remind(IReadOnlySet<ProcessKey> keys, IReadOnlyList<ProcessKey> news)
    {
        var running = _list.Rows.Where(row => !row.Ended && !row.Info.Exited && keys.Contains(row.Key)).ToList();
        if (!running.Exists(row => news.Contains(row.Key))) return;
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
        // A process of a distro is read by the reader of its distro, as root.
        Func<ProcessDetails?> readDetails;
        if (row.Key.System.Length > 0 && _wsl is { } wsl) readDetails = () => wsl.ReadDetails(row.Key, ct);
        else
        {
            var source = Host.ProcessSource;
            readDetails = () => source.ReadDetails(row.Key, ct);
        }

        _ = Task.Run(() =>
        {
            ProcessDetails? details = null;
            string? error = null;
            try
            {
                details = readDetails();
            }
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
                ShowDetails(row, details, text);
            });
        });
    }

    private void ShowDetails(ProcessRow row, ProcessDetails details, StyledText text)
    {
        var dialog = new ValueDialog(Host.App, TextWidth.Clean(row.Title), text, Copy)
        {
            // A title can contain the underscore that would mark a hot key.
            HotKeySpecifier = new System.Text.Rune('\uffff'),
        };
        // The list may have been read again since the dialog was asked for.
        var info = _list.Rows.FirstOrDefault(other => other.Key == row.Key)?.Info ?? row.Info;
        bool windows = Host.ProcessesOnWindows;
        // Root reads the processes of a distro, so nothing is left to read with more rights.
        bool withheld = row.Key.System.Length == 0 && !info.Exited && (windows
            ? details.Folder == null || Withheld(info)
            : details.Folder == null || details.Files == null && !details.FilesUnsupported || info.Program == null || info.Arguments == null);
        string how = windows ? "as administrator" : "with sudo", offNote = windows ? "UAC is off" : "Sudo is off";
        CancellationTokenSource? full = null;
        if (withheld && !Host.Elevated)
        {
            bool off = Host.Sudo == SudoMode.Off;
            dialog.AddAction($"Show all {how}", !off, () => ReadFull(dialog, info, attempt: 1));
            if (off) dialog.Note = offNote;
        }

        DialogScope.Show(Host.App, View, dialog, _ => Stop());

        void Stop()
        {
            if (full == null) return;
            Cancel(ref full);
            _stopFull = null;
        }

        void ReadFull(ValueDialog shown, ProcessInfo known, int attempt)
        {
            // One at a time, also over two dialogs.
            if (Disposed || full != null || _stopFull != null) return;
            if (Host.Sudo == SudoMode.Off) { shown.Note = offNote; return; }
            var read = full = new CancellationTokenSource();
            var ct = read.Token;
            var work = windows ? AsAdministrator(known, ct) : WithSudo(known, ct);
            _stopFull = () =>
            {
                Stop();
                shown.Note = "";
            };
            shown.Note = "Reading…";
            _ = Task.Run(async () =>
            {
                (ProcessInfo Info, ProcessDetails Details)? result = null;
                Exception? error = null;
                try { result = await work(); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
                catch (Exception ex) { error = ex; }
                if (ct.IsCancellationRequested) return;
                Host.App.Invoke(() =>
                {
                    if (full != read) return;
                    Cancel(ref full);
                    _stopFull = null;
                    shown.Note = "";
                    string? message = error?.Message;
                    if (error is ProcessReaderException failure && attempt == 1)
                    {
                        if (Authenticate(failure, out message))
                        {
                            ReadFull(shown, known, attempt: 2);
                            return;
                        }
                    }

                    if (error == null)
                    {
                        if (result is { } all && _list.DetailsText(known.Key, all.Details.FilledFrom(details), all.Info) is { } shownText)
                        {
                            shown.Replace(shownText);
                            shown.RemoveAction();
                            return;
                        }

                        message = $"The process {known.Key.Pid} has ended.";
                    }
                    else message = error is ElevationCancelledException ? error.Message : $"Cannot show all {how} · {message}";

                    // The list's status line is behind the dialog, so the dialog says it too.
                    _list.Status(message, true);
                    shown.Say(TextWidth.Clean(message));
                });
            });
        }
    }

    // One reader under sudo reads this process and ends.
    private Func<Task<(ProcessInfo Info, ProcessDetails Details)?>> WithSudo(ProcessInfo known, CancellationToken ct)
    {
        var reader = new ScriptProcesses(Host.ProcessReaderCommand);
        return () =>
        {
            try { return Task.FromResult(reader.ReadFull(known, ct)); }
            finally { reader.Dispose(); }
        };
    }

    // What the elevated copy reads is also kept for the row. No entry is a process that has ended.
    private Func<Task<(ProcessInfo Info, ProcessDetails Details)?>> AsAdministrator(ProcessInfo known, CancellationToken ct)
    {
        var run = Host.ProcessAdministrator;
        var source = Host.ProcessSource;
        ProcessKey[] asked = [known.Key];
        return async () =>
        {
            var learned = ElevatedFormat.ReadProcesses(await run("read", asked, ct), asked);
            if (learned.Count == 0) return null;
            ct.ThrowIfCancellationRequested();
            (source as ILearningSource)?.Learn(learned);
            return (learned[0].Fill(known), new ProcessDetails(learned[0].Folder, null) { FilesUnsupported = true });
        };
    }

    // The values are those of the last read when it is opened.
    private void ShowSystemDetails()
    {
        if (Disposed || Host.Active != this || _list.SystemDetails() is not { } text) return;
        DialogScope.Show(Host.App, View, new ValueDialog(Host.App, "System details", text, Copy), _ => { });
    }

    // The figures of a distro or of the cache.
    private void ShowText(string title, StyledText text)
    {
        if (Disposed || Host.Active != this) return;
        var dialog = new ValueDialog(Host.App, title, text, Copy) { HotKeySpecifier = new System.Text.Rune('\uffff') };
        DialogScope.Show(Host.App, View, dialog, _ => { });
    }

    private void RequestShutDown(string? distro)
    {
        if (Disposed || Host.Active != this || _wsl == null || Host.Wsl is not { } wsl) return;
        if (_pending) { _list.Status("Wait for the current process request to finish."); return; }
        string what = distro ?? ProcessList.WslTitle;
        var running = _wsl.Latest.Select(other => TextWidth.Clean(other.Name)).ToList();
        List<DialogField> fields = [new("", $"Shut down {what}?")];
        if (distro != null) fields.Add(new("", "All that runs in it ends, and gets no chance to save."));
        else
        {
            fields.Add(new("", running.Count == 0 ? "No distro is running. The virtual machine of WSL stops."
                : $"All running distros end: {string.Join(", ", running)}."));
            if (running.Count > 0) fields.Add(new("", "Nothing in them gets a chance to save."));
        }

        Confirm.Choose(Host.App, View, "Shut down", fields, ["_Shut down", "_Cancel"], choice =>
        {
            if (choice != 0 || Disposed || _pending || Host.Active != this) return;
            _pending = _shuttingDown = true;
            _wsl.Pause();
            if (_listed) _list.UpdateDistros(_wsl.Latest);
            _list.Status($"Shutting down {what}…");
            // It goes on when smgr quits, as wsl.exe would be killed half way.
            Background(() => distro is null ? wsl.ShutDownAsync(CancellationToken.None) : wsl.TerminateAsync(distro, CancellationToken.None),
                result => Done(result.Success, result.Error), message => Done(false, message));
        });

        void Done(bool success, string error)
        {
            _pending = _shuttingDown = false;
            _list.Status(TextWidth.Clean(success ? $"{what} was shut down." : $"Cannot shut down {what} · {error}"), !success);
            Read(everything: true);
        }
    }

    private void HasEnded(ProcessRow row) => _list.Status($"The process {row.Key.Pid} has ended.", true);

    private void Copy(string text)
    {
        Host.App.Driver?.WriteRaw(Osc52.Build(text));
        Host.App.Clipboard?.TrySetClipboardData(text);
    }

    public override void Dispose()
    {
        if (Disposed) return;
        Deactivate();
        if (_wsl != null)
        {
            _wsl.Changed -= WslChanged;
            _wsl.Dispose();
        }

        _life.Cancel();
        _life.Dispose();
        base.Dispose();
    }
}
