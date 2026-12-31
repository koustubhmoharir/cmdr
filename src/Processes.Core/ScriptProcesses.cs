using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Processes.Core;

/// <summary>The reader of <see cref="ScriptProcesses"/> failed: it ended, did not answer, or answered what was not expected.</summary>
public sealed class ProcessReaderException(string message, int? exitCode, string error) : IOException(message)
{
    /// <summary>The exit code of the reader, or null when it had not ended.</summary>
    public int? ExitCode => exitCode;

    /// <summary>What the reader, or what started it, wrote as errors, at most 4096 characters.</summary>
    public string Error => error;
}

/// <summary>
/// Reads the processes of a Linux system through a shell that runs elsewhere, such as under sudo or in a WSL distro. One
/// /bin/sh gets a constant script on its input and then requests, one at a time. It answers with the text of the files of /proc, which is parsed here as
/// <see cref="LinuxProcesses"/> parses it. A reader that failed or whose read was cancelled is ended, and the next call starts
/// another. The reader ends when its input closes.
/// </summary>
/// <param name="command">How the reader is started, with its input, output and errors redirected.</param>
/// <param name="system">
/// The <see cref="ProcessKey.System"/> of the keys: empty for this system under other rights, else the name of a WSL distro. For
/// a distro the names of users are those of its /etc/passwd, and the reader's own processes are not listed.
/// </param>
public sealed class ScriptProcesses(Func<ProcessStartInfo> command, string system = "") : IProcessSource, IDisposable
{
    private const int MaxError = 4096;

    /// <summary>
    /// Run by /bin/sh -s. The braces make the shell read all of it before it runs, so that the lines after it are requests:
    /// "what token [PIDs]". An answer has a line "name:content" for each line of a file, and ends with a line "=token". Only the
    /// start of a line is read as a name, so what a file contains cannot pass for another file. The target of a link is one
    /// record ending in NUL, whose NULs and line breaks are exchanged: it has no NUL, so it is one line, and nothing is lost.
    /// Without find's -printf, as in busybox, each link is read by readlink.
    /// </summary>
    internal const string Script = """
        {
        export LC_ALL=C
        cd /proc || exit 3
        a=
        grep -a x /dev/null 2>/dev/null
        [ $? -le 1 ] && a=-a
        printing=
        find /dev/null -maxdepth 0 -printf x >/dev/null 2>&1 && printing=1
        exchange() { tr '\0\n' '\n\0'; }
        links() {
          if [ "$printing" ]; then
            find "$@" -maxdepth 0 -printf '%p:%l\0'
          else
            for f do t=$(readlink "$f") && printf '%s:%s\0' "$f" "$t"; done
          fi 2>/dev/null | exchange
        }
        # below PATTERN FOLDER...: the links in the folders whose target matches.
        below() {
          pattern=$1
          shift
          if [ "$printing" ]; then
            find "$@" -mindepth 1 -maxdepth 1 -lname "$pattern" -printf '%p:%l\0'
          else
            for d do
              for f in "$d"/*; do
                t=$(readlink "$f") || continue
                case $t in $pattern) printf '%s:%s\0' "$f" "$t" ;; esac
              done
            done
          fi 2>/dev/null | exchange
        }
        # sockets FOLDER...: the links to sockets in the folders. Without -printf one ls lists them all, as a readlink for each
        # open file of the system takes seconds. With /dev/null it always names the folders.
        sockets() {
          if [ "$printing" ]; then
            below 'socket:*' "$@"
            return
          fi
          ls -l /dev/null "$@" 2>/dev/null | grep $a -E '^[0-9]+/fd:$| -> socket:\[[0-9]+\]$' | while read -r line; do
            case $line in
              [0-9]*/fd:) folder=${line%:} ;;
              *) link=${line% -> *}
                 printf '%s/%s:%s\0' "$folder" "${link##* }" "${line##* -> }" ;;
            esac
          done | exchange
        }
        # of FILE COMMAND...: runs the command with this file of each process that was asked for.
        of() {
          name=$1
          shift
          [ "$pids" ] || return 0
          if [ "$pids" = all ]; then
            "$@" [0-9]*/$name
            return
          fi
          for p in $pids; do set -- "$@" "$p/$name"; done
          "$@"
        }
        printf 'cmdr-processes hz %s page %s shell %s\n' "$(getconf CLK_TCK 2>/dev/null)" "$(getconf PAGESIZE 2>/dev/null)" "$$"
        while read -r what token pids; do
          case $pids in
            all) ;;
            *[!0-9\ ]*) exit 4 ;;
          esac
          case $what in
            fast)
              grep -Hs $a '' stat meminfo pressure/memory vmstat sys/vm/overcommit_memory
              grep -Hs $a '' [0-9]*/stat
              grep -Hs $a '' [0-9]*/io
              grep -Hs $a '' [0-9]*/statm ;;
            slow)
              of cmdline grep -Hs $a ''
              of cgroup grep -Hs $a ''
              of exe links
              of fd sockets
              of ns/net links
              of status grep -Hs $a -E '^(Uid|VmHWM|VmRSS|VmSwap):' ;;
            net)
              of net/tcp grep -Hs $a ''
              of net/tcp6 grep -Hs $a '' ;;
            users)
              grep -Hs $a '' /etc/passwd ;;
            details)
              grep -Hs $a '' "$pids/stat"
              links "$pids/cwd"
              if ls "$pids/fd/." >/dev/null 2>&1; then
                printf '%s/fd:\n' "$pids"
                below '*' "$pids/fd"
              fi
              grep -Hs $a '' "./$pids/stat" ;;
            *) exit 4 ;;
          esac
          printf '=%s\n' "$token"
        done
        exit
        }

        """;

    private readonly ProcessReading _reading = new();

    // The users of a distro, by uid. Used by one request at a time, as the reader is.
    private Dictionary<uint, string> _passwd = [];
    private bool _passwdAsked;

    // One request at a time goes to the one reader.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _state = new();
    private Connection? _connection;
    private bool _disposed;

    /// <summary>The clock of <see cref="ProcessSnapshot.At"/> and of the values that are read less often.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>How long an answer may take.</summary>
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long the first line of a new reader may take, or null for <see cref="Timeout"/>.</summary>
    internal TimeSpan? GreetingTimeout { get; init; }

    /// <summary>The most bytes of one answer.</summary>
    internal int Limit { get; init; } = 64 * 1024 * 1024;

    /// <summary>The reader that reads with the rights of root. It never asks for a password.</summary>
    public static ProcessStartInfo Sudo()
    {
        var start = new ProcessStartInfo("/usr/bin/sudo")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["LC_ALL"] = "C";
        foreach (string argument in (ReadOnlySpan<string>)["-n", "/bin/sh", "-s"])
            start.ArgumentList.Add(argument);
        return start;
    }

    public ProcessSnapshot Read(bool everything, CancellationToken ct) => Use(reader =>
    {
        var pass = _reading.Start(everything, Clock);
        var fast = reader.Ask("fast", ct);
        if (fast.SystemStat is null || fast.Meminfo is null)
            throw reader.Fail("The reader did not send what the system says about itself.");

        var (boot, processors) = ProcFile.ParseSystemStat(fast.SystemStat);
        var (used, total) = ProcessReading.Memory(fast.Meminfo);
        var figures = ProcessReading.Figures(fast.Meminfo, fast.Pressure, fast.Vmstat) with
        {
            CommitEnforced = ProcFile.ParseCommitEnforced(fast.Overcommit),
        };

        var stats = new List<(int Pid, ProcFile.Stat Stat, Files Files)>();
        foreach (var (pid, files) in fast.Processes.OrderBy(entry => entry.Key))
        {
            if (files.Stat is { } text && ProcFile.ParseStat(text) is { } parsed)
                stats.Add((pid, parsed, files));
        }

        var own = system.Length > 0 ? Below(reader.ShellPid, stats) : [];
        var listed = new List<(ProcessKey Key, ProcFile.Stat Stat, ProcessReading.Measured Measured, ProcessReading.Slow? Kept)>();
        foreach (var (pid, stat, files) in stats)
        {
            if (own.Contains(pid))
                continue;
            pass.CountThreads(stat);

            // Without statm the process ended while it was read.
            if (files.Statm is null || (stat.Flags & ProcessReading.KernelThread) != 0)
                continue;

            var key = new ProcessKey(system, pid, stat.StartTicks);
            var measured = ProcessReading.Measured.Of(files.Statm, reader.PageSize, files.Io is { } io ? ProcFile.ParseIo(io) : null);
            listed.Add((key, stat, measured, pass.Kept(key, stat.Name)));
        }

        var needed = listed.Where(process => process.Kept is null).Select(process => process.Key.Pid).ToList();
        var slow = needed.Count == 0 ? null : reader.Ask(pass.All ? "slow all" : $"slow {Pids(needed)}", ct);

        if (pass.All)
            _passwdAsked = false;
        if (slow is not null)
            ReadUsers(reader, needed.Select(pid => slow.Processes.GetValueOrDefault(pid)), ct);

        var namespaces = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var (key, stat, measured, kept) in listed)
        {
            if (kept is not null)
            {
                pass.Add(stat, key, measured, kept, boot, reader.TicksPerSecond);
                continue;
            }

            // Every process has a Uid line, so one without it ended.
            if (slow is null || !slow.Processes.TryGetValue(key.Pid, out var files) || files.Status is null)
                continue;

            pass.Add(stat, key, measured, SlowOf(stat.Name, files), boot, reader.TicksPerSecond);
            if (files.Space is { } space)
            {
                if (!namespaces.TryGetValue(space, out var members))
                    namespaces[space] = members = [];
                members.Add(key.Pid);
            }

            pass.Sockets(files.Descriptors.Select(descriptor => ProcFile.ParseSocket(descriptor.Target)).OfType<long>().ToList());
        }

        var listening = new Dictionary<long, int>();
        // Two of each namespace, as the first can be gone.
        var tables = namespaces.Values.SelectMany(members => members.Take(2)).ToList();
        if (pass.HasSockets && tables.Count > 0)
        {
            foreach (var files in reader.Ask($"net {Pids(tables)}", ct).Processes.Values)
            {
                if (files.Tcp is { } tcp)
                    ProcFile.ParseListening(tcp, listening);
                if (files.Tcp6 is { } tcp6)
                    ProcFile.ParseListening(tcp6, listening);
            }
        }

        return pass.Finish(listening, processors, used, total, figures);
    }, ct);

    public ProcessDetails? ReadDetails(ProcessKey key, CancellationToken ct)
    {
        if (!Valid(key))
            return null;
        return Use(reader => Details(reader, key, ct)?.Details, ct);
    }

    /// <summary>
    /// Reads all that <see cref="Read"/> and <see cref="ReadDetails"/> read about one process, but not its ports. Null when it
    /// has ended. A value that is not read keeps the one of <paramref name="known"/>.
    /// </summary>
    public (ProcessInfo Info, ProcessDetails Details)? ReadFull(ProcessInfo known, CancellationToken ct)
    {
        var key = known.Key;
        if (!Valid(key))
            return null;

        return Use<(ProcessInfo, ProcessDetails)?>(reader =>
        {
            var slow = reader.Ask($"slow {Pids([key.Pid])}", ct);
            // The start time is checked after this too, so that all of it is of this process.
            if (Details(reader, key, ct) is not { } details)
                return null;
            if (!slow.Processes.TryGetValue(key.Pid, out var files) || files.Status is null)
                return null;

            ReadUsers(reader, [files], ct);
            var read = SlowOf(known.Name, files);
            return (known with
            {
                Arguments = details.State == 'Z' ? null : read.Arguments ?? known.Arguments,
                Program = read.Program ?? known.Program,
                User = read.User ?? known.User,
                Swap = read.Swap ?? known.Swap,
                PeakResident = read.PeakResident ?? known.PeakResident,
                Service = read.Service ?? known.Service,
            }, details.Details);
        }, ct);
    }

    private bool Valid(ProcessKey key) => key.System == system && key.Pid > 0;

    // A process and all that it started.
    private static HashSet<int> Below(int top, List<(int Pid, ProcFile.Stat Stat, Files Files)> stats)
    {
        var children = stats.ToLookup(process => process.Stat.ParentPid, process => process.Pid);
        var below = new HashSet<int>();
        var next = new Stack<int>([top]);
        while (next.TryPop(out int pid))
        {
            if (pid > 0 && below.Add(pid))
            {
                foreach (int child in children[pid])
                    next.Push(child);
            }
        }

        return below;
    }

    // The names of a distro's users are asked for when one is missing.
    private void ReadUsers(Connection reader, IEnumerable<Files?> processes, CancellationToken ct)
    {
        if (system.Length == 0 || _passwdAsked
            || !processes.Any(files => files?.Status is { } status && ProcFile.ParseUid(status) is { } uid && !_passwd.ContainsKey(uid)))
            return;

        _passwd = ProcFile.ParsePasswd(reader.Ask("users", ct).Passwd);
        _passwdAsked = true;
    }

    private string UserName(uint uid) =>
        system.Length == 0 ? _reading.UserName(uid)
        : _passwd.TryGetValue(uid, out string? name) ? name : uid.ToString(CultureInfo.InvariantCulture);

    private static string Pids(IEnumerable<int> pids) => string.Join(' ', pids.Select(pid => pid.ToString(CultureInfo.InvariantCulture)));

    private static (char State, ProcessDetails Details)? Details(Connection reader, ProcessKey key, CancellationToken ct)
    {
        var answer = reader.Ask($"details {Pids([key.Pid])}", ct);
        if (!answer.Processes.TryGetValue(key.Pid, out var files)
            || files.Stat is null || ProcFile.ParseStat(files.Stat) is not { } before || before.StartTicks != key.Started
            || files.StatAgain is null || ProcFile.ParseStat(files.StatAgain) is not { } after || after.StartTicks != key.Started)
            return null;

        IReadOnlyList<string>? open = null;
        if (files.Listed)
            open = files.Descriptors.OrderBy(d => d.Number).Select(d => d.Target).Distinct(StringComparer.Ordinal).ToList();
        return (after.State, new ProcessDetails(files.Folder, open));
    }

    private ProcessReading.Slow SlowOf(string name, Files files)
    {
        var slow = new ProcessReading.Slow { Name = name };
        if (files.Cmdline is { } cmdline)
            slow.Arguments = ProcFile.ParseCmdline(cmdline);
        if (files.Status is { } status)
        {
            (slow.Swap, slow.PeakResident) = ProcFile.ParseStatusMemory(status);
            if (ProcFile.ParseUid(status) is { } uid)
                slow.User = UserName(uid);
        }
        if (files.Cgroup is { } cgroup)
            slow.Service = ProcFile.ParseService(cgroup);
        slow.SetProgram(files.Program);
        return slow;
    }

    private T Use<T>(Func<Connection, T> work, CancellationToken ct)
    {
        _gate.Wait(ct);
        try
        {
            Connection? reader = null;
            bool good = false;
            try
            {
                reader = Open(ct);
                var result = work(reader);
                good = true;
                return result;
            }
            finally
            {
                // Whatever went wrong, what the reader still sends belongs to no request.
                if (!good)
                    Drop(reader);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private Connection Open(CancellationToken ct)
    {
        lock (_state)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connection is not null)
                return _connection;
        }

        Process process;
        try
        {
            process = Process.Start(command()) ?? throw new InvalidOperationException("No process was started.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            throw new ProcessReaderException($"Cannot start the reader: {ex.Message}", null, ex.Message);
        }

        var connection = new Connection(process, this);
        lock (_state)
        {
            if (_disposed)
            {
                connection.End();
                throw new ObjectDisposedException(nameof(ScriptProcesses));
            }

            _connection = connection;
        }

        try
        {
            connection.Greet(ct);
        }
        catch
        {
            Drop(connection);
            throw;
        }

        return connection;
    }

    private void Drop(Connection? reader)
    {
        lock (_state)
        {
            if (reader is null || _connection == reader)
            {
                reader ??= _connection;
                _connection = null;
            }
        }

        reader?.End();
    }

    /// <summary>Ends the reader. It does not wait for it.</summary>
    public void Dispose()
    {
        Connection? reader;
        lock (_state)
        {
            _disposed = true;
            reader = _connection;
            _connection = null;
        }

        reader?.End();
    }

    // What an answer says about one process. A null value was not sent.
    private sealed class Files
    {
        public byte[]? Stat, StatAgain, Statm, Io, Cmdline, Status, Cgroup, Tcp, Tcp6;
        public string? Program, Folder, Space;
        public bool Listed;
        public readonly List<(int Number, string Target)> Descriptors = [];
    }

    private sealed class Answer
    {
        public byte[]? SystemStat, Meminfo, Pressure, Vmstat, Overcommit, Passwd;
        public readonly Dictionary<int, Files> Processes = [];

        /// <summary>Takes the lines of an answer apart, or returns false when a line has no name that is expected.</summary>
        public bool Parse(ReadOnlySpan<byte> text)
        {
            ReadOnlySpan<byte> name = default;
            var content = new MemoryStream();
            while (!text.IsEmpty)
            {
                int end = text.IndexOf((byte)'\n');
                if (end < 0)
                    return false;
                var line = text[..end];
                text = text[(end + 1)..];
                int colon = line.IndexOf((byte)':');
                if (colon <= 0)
                    return false;

                if (line[..colon].SequenceEqual(name))
                {
                    content.WriteByte((byte)'\n');
                }
                else
                {
                    if (!name.IsEmpty && !Take(name, content.ToArray()))
                        return false;
                    name = line[..colon];
                    content.SetLength(0);
                }

                content.Write(line[(colon + 1)..]);
            }

            return name.IsEmpty || Take(name, content.ToArray());
        }

        private bool Take(ReadOnlySpan<byte> bytes, byte[] content)
        {
            string name = Encoding.ASCII.GetString(bytes);
            if (name == "stat")
            {
                SystemStat = content;
                return true;
            }

            if (name == "meminfo")
            {
                Meminfo = content;
                return true;
            }

            if (name == "pressure/memory")
            {
                Pressure = content;
                return true;
            }

            if (name == "vmstat")
            {
                Vmstat = content;
                return true;
            }

            if (name == "sys/vm/overcommit_memory")
            {
                Overcommit = content;
                return true;
            }

            if (name == "/etc/passwd")
            {
                Passwd = content;
                return true;
            }

            bool again = name.StartsWith("./", StringComparison.Ordinal);
            if (again)
                name = name[2..];
            int slash = name.IndexOf('/');
            if (slash < 0 || !int.TryParse(name.AsSpan(0, slash), NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
                return false;
            if (!Processes.TryGetValue(pid, out var files))
                Processes[pid] = files = new Files();

            string file = name[(slash + 1)..];
            if (again)
            {
                files.StatAgain = content;
                return file == "stat";
            }

            switch (file)
            {
                case "stat": files.Stat = content; break;
                case "statm": files.Statm = content; break;
                case "io": files.Io = content; break;
                case "cmdline": files.Cmdline = content; break;
                case "status": files.Status = content; break;
                case "cgroup": files.Cgroup = content; break;
                case "net/tcp": files.Tcp = content; break;
                case "net/tcp6": files.Tcp6 = content; break;
                case "exe": files.Program = Target(content); break;
                case "cwd": files.Folder = Target(content); break;
                case "ns/net": files.Space = Target(content); break;
                case "fd": files.Listed = true; break;
                default:
                    if (!file.StartsWith("fd/", StringComparison.Ordinal)
                        || !int.TryParse(file.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                        return false;
                    if (Target(content) is { } target)
                        files.Descriptors.Add((number, target));
                    break;
            }

            return true;
        }

        // The line breaks of a target came as NULs. A link that is refused has no target.
        private static string? Target(byte[] content)
        {
            content.AsSpan().Replace((byte)0, (byte)'\n');
            return content.Length == 0 ? null : Encoding.UTF8.GetString(content);
        }
    }

    private sealed class Connection
    {
        private readonly Process _process;
        private readonly ScriptProcesses _owner;
        private readonly Task _errorsRead;
        private readonly StringBuilder _errors = new();
        private int _ended;

        public long TicksPerSecond { get; private set; }

        public long PageSize { get; private set; }

        public int ShellPid { get; private set; }

        public Connection(Process process, ScriptProcesses owner)
        {
            _process = process;
            _owner = owner;
            _errorsRead = KeepErrors(process.StandardError);
        }

        // Errors are read all the time, so that the reader never waits for room to write them.
        private async Task KeepErrors(StreamReader reader)
        {
            var buffer = new char[1024];
            try
            {
                int count;
                while ((count = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
                {
                    lock (_errors)
                        _errors.Append(buffer, 0, Math.Min(count, MaxError - _errors.Length));
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        public void Greet(CancellationToken ct)
        {
            var script = Encoding.UTF8.GetBytes(Script.Replace("\r\n", "\n"));
            string hello = Encoding.ASCII.GetString(Exchange(script, static answer => answer.IndexOf((byte)'\n') >= 0,
                _owner.GreetingTimeout ?? _owner.Timeout, ct));
            var parts = hello.TrimEnd('\n').Split(' ');
            if (parts is not ["cmdr-processes", "hz", var ticks, "page", var page, "shell", var shell] || hello.IndexOf('\n') != hello.Length - 1
                || !int.TryParse(shell, NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
                throw Fail("The reader started with something unexpected.");
            ShellPid = pid;

            // Without getconf these are taken from the system smgr runs on.
            TicksPerSecond = long.TryParse(ticks, NumberStyles.None, CultureInfo.InvariantCulture, out long hz) && hz > 0
                ? hz : ProcessReading.TicksPerSecond();
            PageSize = long.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out long size) && size > 0
                ? size : Environment.SystemPageSize;
        }

        public Answer Ask(string request, CancellationToken ct)
        {
            string token = Guid.NewGuid().ToString("N");
            int space = request.IndexOf(' ');
            string line = space < 0 ? $"{request} {token}\n" : $"{request[..space]} {token}{request[space..]}\n";
            byte[] end = Encoding.ASCII.GetBytes($"={token}\n");
            byte[] bytes = Exchange(Encoding.ASCII.GetBytes(line),
                answer => answer.EndsWith(end) && (answer.Length == end.Length || answer[^(end.Length + 1)] == '\n'), _owner.Timeout, ct);

            var parsed = new Answer();
            return parsed.Parse(bytes.AsSpan(0, bytes.Length - end.Length)) ? parsed : throw Fail("The answer of the reader is not understood.");
        }

        private delegate bool Complete(ReadOnlySpan<byte> answer);

        // Sends and reads until the answer is complete, all within the time limit.
        private byte[] Exchange(byte[] send, Complete complete, TimeSpan timeout, CancellationToken ct)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            try
            {
                var input = _process.StandardInput.BaseStream;
                var output = _process.StandardOutput.BaseStream;
                Task.Run(async () =>
                {
                    await input.WriteAsync(send, limit.Token).ConfigureAwait(false);
                    await input.FlushAsync(limit.Token).ConfigureAwait(false);
                }, CancellationToken.None).WaitAsync(limit.Token).GetAwaiter().GetResult();

                var bytes = new MemoryStream();
                var buffer = new byte[65536];
                while (true)
                {
                    int count = output.ReadAsync(buffer, limit.Token).AsTask().WaitAsync(limit.Token).GetAwaiter().GetResult();
                    if (count == 0)
                        throw Fail("The reader ended.");
                    if (bytes.Length + count > _owner.Limit)
                        throw Fail("The answer of the reader is too long.");
                    bytes.Write(buffer, 0, count);
                    if (complete(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)))
                        return bytes.ToArray();
                }
            }
            catch (OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                throw Fail($"The reader did not answer within {timeout.TotalSeconds:0.#} seconds.");
            }
            catch (Exception ex) when (ex is IOException and not ProcessReaderException or ObjectDisposedException or InvalidOperationException)
            {
                ct.ThrowIfCancellationRequested();
                // A reader that ended at once is found when its script is sent.
                throw Fail("The reader ended.");
            }
        }

        /// <summary>The exception for a failure, with the errors and the exit code of a reader that has ended.</summary>
        public ProcessReaderException Fail(string message)
        {
            // Disposing is what ends a read that runs meanwhile, and is no failure of the reader.
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _owner._disposed), _owner);

            int? code = null;
            try
            {
                // An ending reader closes its output a moment before it is gone.
                if (_process.WaitForExit(500))
                {
                    code = _process.ExitCode;
                    _errorsRead.Wait(TimeSpan.FromSeconds(1));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }

            string error;
            lock (_errors)
                error = _errors.ToString().Trim();
            return new ProcessReaderException(error.Length == 0 ? message : $"{message} {error}", code, error);
        }

        /// <summary>
        /// Closes the input, which ends the reader, and the output, and then waits for it away from the caller. A reader of
        /// another user cannot be killed, so the closed input is what ends it.
        /// </summary>
        public void End()
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0)
                return;

            Close(() => _process.StandardInput.BaseStream.Dispose());
            Close(() => _process.StandardOutput.BaseStream.Dispose());
            _ = Task.Run(async () =>
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    await _process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    Close(() => _process.Kill());
                }

                _process.Dispose();
            });

            static void Close(Action close)
            {
                try { close(); }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }
}
