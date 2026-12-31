using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Processes.Core;

/// <summary>
/// Ends processes of a Linux system. A process is told from a later one with its PID by its start time, which is compared through
/// a pidfd that was opened before, so that the PID cannot be given to another process between the check and the signal.
/// </summary>
/// <param name="root">The folder that /proc is mounted on.</param>
public sealed partial class LinuxProcessEnder(string root = "/proc") : IProcessEnder
{
    private const int SigHangUp = 1, SigKill = 9, SigTerm = 15;
    private const int NotPermitted = 1, NoProcess = 3, NotImplemented = 38;

    // The same numbers on x86-64 and arm64.
    private const int PidfdSendSignal = 424, PidfdOpen = 434;

    /// <summary>
    /// Run by /bin/sh under sudo, and in a WSL distro. It is a constant: the signal and the processes, as PID:start, are its arguments only.
    /// It reads the whole stat file, as the name can hold line breaks, spaces and parentheses, and takes the fields after
    /// the last ")". The start time is the 20th of those. With "quiet" first it prints nothing, for sudo that has the terminal.
    /// </summary>
    internal const string Script = """
        if [ "$1" = quiet ]; then
            exec >/dev/null
            shift
        fi
        signal=$1
        shift
        status=0
        set -f
        read_start() {
            line=
            {
                part=
                while IFS= read -r part || [ -n "$part" ]; do
                    line="$line$part "
                    part=
                done < "/proc/$1/stat"
            } 2>/dev/null
            set -- ${line##*\) }
            now=${20}
        }
        # An interactive shell ignores TERM, and ends when its terminal hangs up.
        choose_signal() {
            send=$signal
            [ "$signal" = TERM ] || return 0
            while read -r field mask rest; do
                [ "$field" = SigIgn: ] || continue
                [ $((0x$mask & 0x4001)) -eq $((0x4000)) ] && send=HUP
                break
            done < "/proc/$1/status" 2>/dev/null
            return 0
        }
        for item do
            pid=${item%%:*}
            start=${item#*:}
            result=gone
            read_start "$pid"
            if [ "$now" = "$start" ]; then
                choose_signal "$pid"
                if kill -s "$send" "$pid" 2>/dev/null; then
                    result=ended
                else
                    read_start "$pid"
                    if [ "$now" = "$start" ]; then
                        result=denied
                        status=1
                    fi
                fi
            fi
            echo "$pid $result"
        done
        exit $status
        """;

    /// <summary>Acts as a kernel without pidfd, for tests.</summary>
    internal bool WithoutPidfd { get; init; }

    /// <summary>Sends the signal in place of the system and gives the error number, or 0, for tests.</summary>
    internal Func<int, int, int>? Send { get; init; }

    public Task<IReadOnlyList<EndResult>> EndAsync(IReadOnlyList<ProcessKey> keys, bool force, CancellationToken ct)
    {
        var results = new List<EndResult>(keys.Count);
        foreach (var key in keys)
        {
            ct.ThrowIfCancellationRequested();
            results.Add(End(key, force ? SigKill : SigTerm));
        }

        return Task.FromResult<IReadOnlyList<EndResult>>(results);
    }

    // PID 1 ends the system, and 0 and negative numbers stand for groups of processes.
    private static bool Valid(ProcessKey key) => key.System.Length == 0 && key.Pid > 1 && key.Started >= 0;

    private EndResult End(ProcessKey key, int signal)
    {
        if (!Valid(key))
            return new(key, EndOutcome.Failed, "This process cannot be ended here.");

        int descriptor = -1;
        try
        {
            if (!WithoutPidfd)
            {
                descriptor = (int)Syscall(PidfdOpen, key.Pid, 0);
                if (descriptor < 0 && Marshal.GetLastPInvokeError() is var refused && refused != NotImplemented)
                    return Failure(key, refused);
            }

            if (Check(key) is { } result)
                return result;

            if (signal == SigTerm && HearsOnlyHangUp(key.Pid))
                signal = SigHangUp;

            int error;
            if (Send is { } send)
                error = send(key.Pid, signal);
            else if (descriptor >= 0)
                error = Syscall(PidfdSendSignal, descriptor, signal, 0, 0) == 0 ? 0 : Marshal.GetLastPInvokeError();
            else
                error = Kill(key.Pid, signal) == 0 ? 0 : Marshal.GetLastPInvokeError();

            return error == 0 ? new(key, EndOutcome.Signalled, "") : Failure(key, error);
        }
        finally
        {
            if (descriptor >= 0)
                _ = Close(descriptor);
        }
    }

    // An interactive shell ignores SIGTERM, and ends when its terminal hangs up.
    private bool HearsOnlyHangUp(int pid)
    {
        try
        {
            return ProcFile.IgnoresOnly(File.ReadAllBytes(Path.Combine(root, pid.ToString(CultureInfo.InvariantCulture), "status")), SigTerm, SigHangUp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Null when the PID still belongs to the process.
    private EndResult? Check(ProcessKey key)
    {
        try
        {
            var stat = File.ReadAllBytes(Path.Combine(root, key.Pid.ToString(CultureInfo.InvariantCulture), "stat"));
            return ProcFile.ParseStat(stat) is { } read && read.StartTicks == key.Started ? null : Failure(key, NoProcess);
        }
        catch (UnauthorizedAccessException)
        {
            return Failure(key, NotPermitted);
        }
        catch (IOException)
        {
            return Failure(key, NoProcess);
        }
    }

    private static EndResult Failure(ProcessKey key, int error) => error switch
    {
        NoProcess => new(key, EndOutcome.Gone, "It has ended already."),
        NotPermitted => new(key, EndOutcome.Denied, "Not permitted."),
        _ => new(key, EndOutcome.Failed, Marshal.GetPInvokeErrorMessage(error)),
    };

    /// <summary>
    /// The command that ends processes with sudo. Without <paramref name="interactive"/> sudo never asks for a password, and the
    /// output is redirected for <see cref="ParseElevated"/>. With it, sudo has the terminal.
    /// </summary>
    /// <exception cref="ArgumentException">A key is not of this system, or its PID cannot be ended.</exception>
    public static ProcessStartInfo Elevated(IReadOnlyList<ProcessKey> keys, bool force, bool interactive)
    {
        if (keys.Count == 0 || !keys.All(Valid))
            throw new ArgumentException("Expected processes of this system.", nameof(keys));

        var start = new ProcessStartInfo("/usr/bin/sudo")
        {
            UseShellExecute = false,
            RedirectStandardOutput = !interactive,
            RedirectStandardError = !interactive,
        };
        start.Environment["LC_ALL"] = "C";
        if (!interactive)
            start.ArgumentList.Add("-n");
        foreach (string argument in (ReadOnlySpan<string>)["/bin/sh", "-c", Script, "cmdr-end"])
            start.ArgumentList.Add(argument);
        if (interactive)
            start.ArgumentList.Add("quiet");
        start.ArgumentList.Add(force ? "KILL" : "TERM");
        foreach (var key in keys)
            start.ArgumentList.Add(string.Create(CultureInfo.InvariantCulture, $"{key.Pid}:{key.Started}"));
        return start;
    }

    /// <summary>The results of the output of <see cref="Elevated"/>, in the order of the keys. A process without an answer has failed.</summary>
    public static IReadOnlyList<EndResult> ParseElevated(string output, IReadOnlyList<ProcessKey> keys)
    {
        var answers = new Dictionary<int, Queue<string>>();
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split(' ');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
                continue;
            if (!answers.TryGetValue(pid, out var queue))
                answers[pid] = queue = new();
            queue.Enqueue(parts[1]);
        }

        return keys.Select(key => (answers.TryGetValue(key.Pid, out var queue) && queue.TryDequeue(out var answer) ? answer : "") switch
        {
            "ended" => new EndResult(key, EndOutcome.Signalled, ""),
            "gone" => Failure(key, NoProcess),
            "denied" => Failure(key, NotPermitted),
            _ => new EndResult(key, EndOutcome.Failed, "There was no answer for this process."),
        }).ToList();
    }

    [LibraryImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static partial nint Syscall(nint number, nint first, nint second);

    [LibraryImport("libc", EntryPoint = "syscall", SetLastError = true)]
    private static partial nint Syscall(nint number, nint first, nint second, nint third, nint fourth);

    [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static partial int Kill(int pid, int signal);

    [LibraryImport("libc", EntryPoint = "close")]
    private static partial int Close(int descriptor);
}
