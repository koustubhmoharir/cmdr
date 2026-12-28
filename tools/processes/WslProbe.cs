using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ProcessProbe;

/// <summary>The reader of a distro: a shell script on the input of /bin/sh, which answers requests until its input closes.</summary>
internal static class WslProbe
{
    // The braces make the shell read the whole script before it runs, so that the lines after it are requests. Every line of a file has the file's name
    // before it (grep -H), and an answer ends with the token of its request.
    private const string Script = """
        {
        export LC_ALL=C
        cd /proc || exit 3
        a=
        grep -a x /dev/null 2>/dev/null
        [ $? -le 1 ] && a=-a
        hz=$(getconf CLK_TCK 2>/dev/null || echo unknown)
        page=$(getconf PAGESIZE 2>/dev/null || echo unknown)
        printf 'uid %s hz %s page %s grep-a %s\n' "$(id -u)" "$hz" "$page" "${a:-no}"
        while read -r what token; do
          case $what in
            fast) grep -Hs $a '' [0-9]*/stat [0-9]*/statm ;;
            full) grep -Hs $a '' [0-9]*/stat [0-9]*/statm [0-9]*/io [0-9]*/cmdline
                  grep -HsE $a '^(Uid|VmSwap):' [0-9]*/status ;;
            ports) grep -hs '' net/tcp net/tcp6
                   ls -l [0-9]*/fd 2>/dev/null | grep $a -E '^[0-9]+/fd:|socket:' ;;
            mem) grep -E '^(MemTotal|MemFree|Buffers|Cached|SReclaimable):' meminfo ;;
          esac
          printf '\n=%s\n' "$token"
        done
        exit
        }

        """;

    internal static async Task Run(bool idle)
    {
        var all = await List("--list", "--quiet");
        var running = await List("--list", "--running", "--quiet");
        Console.WriteLine($"{all.Count} distros, running: {(running.Count == 0 ? "none" : string.Join(", ", running))}");
        foreach (string distro in running)
        {
            Console.WriteLine($"\n-- {distro}");
            try { await Read(distro, local: false); }
            catch (Exception ex) { Console.WriteLine($"FAILED: {ex.GetType().Name}: {ex.Message}"); }
        }

        var after = await List("--list", "--running", "--quiet");
        Console.WriteLine($"\nRunning afterwards: {(after.Count == 0 ? "none" : string.Join(", ", after))}");
        if (idle) await Idle(running);
    }

    // Reads one distro as the tab would, and checks that the reader ends with its input and with its wsl.exe.
    internal static async Task Read(string distro, bool local)
    {
        var clock = Stopwatch.StartNew();
        using (var reader = await Reader.Open(distro, local))
        {
            Console.WriteLine($"Reader ready after {clock.ElapsedMilliseconds} ms: {reader.Hello}");
            string full = "";
            foreach (string request in new[] { "full", "full", "fast", "fast", "ports", "mem" })
            {
                clock.Restart();
                string answer = await reader.Ask(request);
                Console.WriteLine($"  {request,-5} {clock.ElapsedMilliseconds,5} ms  {answer.Length / 1024.0,7:0} KB  {Describe(request, answer)}");
                if (request == "full") full = answer;
            }

            long before = Ticks(full);
            clock.Restart();
            await Task.Delay(3000);
            long after = Ticks(await reader.Ask("full"));
            Console.WriteLine($"  CPU of its processes over {clock.Elapsed.TotalSeconds:0.0} s: {(after - before) / clock.Elapsed.TotalSeconds:0.0} ticks a second, reader included");
            Console.WriteLine($"  Readers found while it is open (should be 1): {await Left(distro, local, reader.Mark)}");
            clock.Restart();
            Console.WriteLine($"  Ends with its input: {await reader.Close()} ({clock.ElapsedMilliseconds} ms){reader.Errors()}");
            Console.WriteLine($"  Left behind: {await Left(distro, local, reader.Mark)}");
        }

        using var killed = await Reader.Open(distro, local);
        killed.Kill();
        await Task.Delay(2000);
        Console.WriteLine($"  Left behind when {(local ? "its shell" : "wsl.exe")} is killed: {await Left(distro, local, killed.Mark)}");
    }

    private static string Describe(string request, string answer)
    {
        string[] lines = answer.Split('\n');
        int Files(string name) => lines.Select(l => Regex.Match(l, $"^([0-9]+)/{name}:")).Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().Count();
        return request switch
        {
            "full" => $"{Files("stat")} processes, {Files("cmdline")} command lines, {Files("io")} disk counters, {Files("status")} owners, private memory {Anonymous(lines) / 1024} MB",
            "fast" => $"{Files("stat")} processes",
            "ports" => $"{lines.Count(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries) is [_, _, _, "0A", ..])} listening, {lines.Count(l => l.Contains("-> socket:"))} open sockets",
            _ => string.Join(", ", lines.Where(l => l.Length > 0).Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Select(p => $"{p[0]} {long.Parse(p[1], CultureInfo.InvariantCulture) / 1024} MB")),
        };
    }

    // The lines of a file of every process. Only the start of a line is the file's name: a command line can contain the same text.
    private static IEnumerable<string> Texts(string[] lines, string file) =>
        lines.Where(l => Regex.IsMatch(l, $"^[0-9]+/{file}:")).Select(l => l[(l.IndexOf(':') + 1)..]);

    // The resident pages that belong to no file, in KB. Pages of 4 KB.
    private static long Anonymous(string[] lines) => Texts(lines, "statm")
        .Select(l => l.Split(' ')).Where(p => p.Length > 2).Sum(p => (long.Parse(p[1], CultureInfo.InvariantCulture) - long.Parse(p[2], CultureInfo.InvariantCulture)) * 4);

    // The user and system time of every process. The name is in parentheses and can contain anything, so the fields start after the last one.
    private static long Ticks(string answer) => Texts(answer.Split('\n'), "stat").Where(l => l.Contains(") "))
        .Select(l => l[(l.LastIndexOf(')') + 2)..].Split(' ')).Where(p => p.Length > 12).Sum(p => long.Parse(p[11], CultureInfo.InvariantCulture) + long.Parse(p[12], CultureInfo.InvariantCulture));

    // The number of processes with the mark of a reader. The brackets keep the search from finding itself.
    private static async Task<string> Left(string distro, bool local, string mark)
    {
        using var process = Start(distro, local, "check");
        await process.StandardInput.BaseStream.WriteAsync(Encoding.UTF8.GetBytes($"grep -ls '[{mark[0]}]{mark[1..]}' /proc/[0-9]*/cmdline | wc -l\n"));
        process.StandardInput.Close();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        return (await process.StandardOutput.ReadToEndAsync(limit.Token)).Trim();
    }

    private static async Task Idle(List<string> running)
    {
        Console.WriteLine("\n-- Idle test: readers stay open for 60 s, then 2 minutes without them. Leave WSL alone meanwhile.");
        var readers = new List<Reader>();
        try
        {
            foreach (string distro in running) readers.Add(await Reader.Open(distro, false));
            await Task.Delay(TimeSpan.FromSeconds(60));
            Console.WriteLine($"  Running with readers for 60 s: {string.Join(", ", await List("--list", "--running", "--quiet"))}");
            foreach (var reader in readers) await reader.Close();
        }
        finally { foreach (var reader in readers) reader.Dispose(); }

        var last = running;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMinutes(2) && last.Count > 0)
        {
            await Task.Delay(5000);
            var now = await List("--list", "--running", "--quiet");
            foreach (string gone in last.Except(now)) Console.WriteLine($"  {gone} stopped after {clock.Elapsed.TotalSeconds:0} s");
            last = now;
        }

        Console.WriteLine($"  Still running: {(last.Count == 0 ? "none" : string.Join(", ", last))}");
    }

    private static async Task<List<string>> List(params string[] args)
    {
        var start = new ProcessStartInfo("wsl.exe", args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.Environment["WSL_UTF8"] = "1";
        using var process = Process.Start(start)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var bytes = new MemoryStream();
        var errors = process.StandardError.ReadToEndAsync(limit.Token);
        await process.StandardOutput.BaseStream.CopyToAsync(bytes, limit.Token);
        await process.WaitForExitAsync(limit.Token);
        await errors;
        // No running distro is a message and an exit code. An old wsl.exe ignores WSL_UTF8 and answers in UTF-16.
        if (process.ExitCode != 0) return [];
        byte[] data = bytes.ToArray();
        string text = (data.Contains((byte)0) ? Encoding.Unicode : Encoding.UTF8).GetString(data);
        return text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static Process Start(string distro, bool local, string mark)
    {
        string[] shell = ["/bin/sh", "-s", mark];
        var start = local ? new ProcessStartInfo(shell[0], shell[1..]) : new ProcessStartInfo("wsl.exe", ["-d", distro, "-u", "root", "--cd", "/", "--exec", .. shell]);
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        start.RedirectStandardInput = start.RedirectStandardOutput = start.RedirectStandardError = true;
        start.Environment["WSL_UTF8"] = "1";
        return Process.Start(start)!;
    }

    private sealed class Reader : IDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _errors;
        private readonly byte[] _buffer = new byte[65536];

        private Reader(string distro, bool local)
        {
            _process = Start(distro, local, Mark);
            _errors = _process.StandardError.ReadToEndAsync();
        }

        internal string Mark { get; } = "cmdr-probe-" + Guid.NewGuid().ToString("N");
        internal string Hello { get; private set; } = "";

        internal static async Task<Reader> Open(string distro, bool local)
        {
            var reader = new Reader(distro, local);
            try
            {
                // The source can have Windows line ends, which the shell does not accept.
                await reader.Send(Script.Replace("\r\n", "\n"));
                reader.Hello = (await reader.Until("\n")).Trim();
                return reader;
            }
            catch { reader.Dispose(); throw; }
        }

        internal async Task<string> Ask(string request)
        {
            string token = Guid.NewGuid().ToString("N");
            await Send($"{request} {token}\n");
            return await Until($"\n={token}\n");
        }

        internal async Task<bool> Close()
        {
            _process.StandardInput.Close();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await _process.WaitForExitAsync(limit.Token); return true; }
            catch (OperationCanceledException) { return false; }
        }

        internal string Errors() => _errors.IsCompletedSuccessfully && _errors.Result.Trim() is { Length: > 0 } text ? $", messages: {text.Replace("\0", "")}" : "";
        internal void Kill() { _process.Kill(); _process.WaitForExit(5000); }

        public void Dispose()
        {
            try { if (!_process.HasExited) _process.Kill(); }
            catch (InvalidOperationException) { }
            _process.Dispose();
        }

        private async Task Send(string text)
        {
            var input = _process.StandardInput.BaseStream;
            await input.WriteAsync(Encoding.UTF8.GetBytes(text));
            await input.FlushAsync();
        }

        private async Task<string> Until(string end)
        {
            byte[] last = Encoding.ASCII.GetBytes(end);
            using var bytes = new MemoryStream();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (true)
            {
                int count = await _process.StandardOutput.BaseStream.ReadAsync(_buffer, limit.Token);
                if (count == 0) throw new IOException($"The reader ended{Errors()}");
                bytes.Write(_buffer, 0, count);
                if (bytes.GetBuffer().AsSpan(0, (int)bytes.Length).EndsWith(last)) return Encoding.UTF8.GetString(bytes.GetBuffer(), 0, (int)bytes.Length - last.Length);
            }
        }
    }
}
