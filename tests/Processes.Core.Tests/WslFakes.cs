using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Processes.Core.Tests;

/// <summary>A wsl.exe whose lists are what a test says, and whose distros are programs of this system.</summary>
internal sealed class FakeWslHost : IWslHost
{
    private readonly List<string> _calls = [];
    private readonly List<(string Distro, string[] Arguments)> _shells = [];

    /// <summary>The running distros. Their version is 2.</summary>
    public volatile string[] Running = [];

    /// <summary>A list that does not end before this does.</summary>
    public volatile TaskCompletionSource? Gate;

    /// <summary>The lists cannot be had.</summary>
    public volatile bool Broken;

    /// <summary>What a distro's shell is, by its name and the arguments of the script.</summary>
    public Func<string, string[], ProcessStartInfo> Distro = (_, arguments) => Command("/bin/sh", ["-s", .. arguments]);

    /// <summary>What a command gives instead of the lists.</summary>
    public Func<string[], WslOutput>? Answer;

    public string[] Calls
    {
        get { lock (_calls) return [.. _calls]; }
    }

    public int Lists => Calls.Count(call => call == "--list --running --quiet");

    public (string Distro, string[] Arguments)[] Shells
    {
        get { lock (_shells) return [.. _shells]; }
    }

    public async Task<WslOutput> RunAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        string call = string.Join(' ', arguments);
        lock (_calls)
            _calls.Add(call);
        if (Gate is { } gate)
            await gate.Task.WaitAsync(ct);
        if (Broken)
            throw new IOException("wsl.exe did not end.");
        if (Answer is { } answer)
            return answer([.. arguments]);
        var running = Running;
        return Out(call.Contains("--verbose")
            ? "  NAME STATE VERSION\n" + string.Concat(running.Select(name => $"  {name} Running 2\n"))
            : string.Concat(running.Select(name => name + "\n")), running.Length == 0 ? -1 : 0);
    }

    public ProcessStartInfo Start(IReadOnlyList<string> arguments)
    {
        Assert.Equal(["-u", "root", "--cd", "/", "--exec", "/bin/sh", "-s"], arguments.Skip(2).Take(7));
        Assert.Equal("-d", arguments[0]);
        string[] rest = [.. arguments.Skip(9)];
        lock (_shells)
            _shells.Add((arguments[1], rest));
        return Distro(arguments[1], rest);
    }

    public static WslOutput Out(string text, int code = 0) => new(code, Encoding.UTF8.GetBytes(text), []);

    public static ProcessStartInfo Command(string program, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }
}

/// <summary>
/// A shell that takes the script of the reader and answers each request with a file of its folder, so that a test says what a
/// distro runs. It writes down its PID and the requests.
/// </summary>
internal sealed class StandInDistro
{
    private readonly string _folder;
    private readonly string _script;

    public StandInDistro(string parent, string name)
    {
        _folder = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        _script = Path.Combine(_folder, "reader.sh");
        File.WriteAllText(_script, """
            cd "$1"
            while IFS= read -r line; do [ "$line" = exit ] && break; done
            read -r brace || exit
            echo $$ >> pids
            [ -f fail ] && { cat fail >&2; exit 1; }
            echo "cmdr-processes hz 100 page 4096 shell $$"
            while read -r what token pids; do
              echo "$what" >> requests
              # Until the input closes.
              [ -f "stall-$what" ] && { read -r never; exit; }
              while [ -f "hold-$what" ]; do sleep 0.01; done
              [ -f "$what" ] && cat "$what"
              echo "=$token"
            done

            """.ReplaceLineEndings("\n"));
        Runs("init");
    }

    public ProcessStartInfo Start() => FakeWslHost.Command("/bin/sh", [_script, _folder]);

    /// <summary>The processes, from PID 1 on: "init" is WSL's, and any other name is a program of its own.</summary>
    public void Runs(params string[] names)
    {
        var fast = new StringBuilder("stat:cpu0 0 0\nstat:btime 1000\nmeminfo:MemTotal: 1000 kB\nmeminfo:MemAvailable: 400 kB\n");
        var slow = new StringBuilder();
        for (int i = 0; i < names.Length; i++)
        {
            int pid = i + 1;
            string program = names[i] == "init" ? "/init" : "/usr/bin/" + names[i];
            fast.Append($"{pid}/stat:{pid} ({names[i]}) S 0 1 1 0 -1 0 0 0 0 0 1 1 0 0 20 0 1 0 {pid}\n{pid}/statm:100 50 10 0 0 0 0\n");
            slow.Append($"{pid}/status:Uid:\t0\t0\t0\t0\n{pid}/exe:{program}\n");
        }

        // Written at once, as the shell can read them at any time.
        Replace("fast", fast.ToString());
        Replace("slow", slow.ToString());
        Replace("details", $"1/stat:1 (init) S 0 1 1 0 -1 0 0 0 0 0 1 1 0 0 20 0 1 0 1\n1/cwd:/srv\n./1/stat:1 (init) S 0 1 1 0 -1 0 0 0 0 0 1 1 0 0 20 0 1 0 1\n");
    }

    public void Put(string name, string content = "") => Replace(name, content);

    public void Remove(string name) => File.Delete(Path.Combine(_folder, name));

    private void Replace(string name, string content)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path + ".new", content);
        File.Move(path + ".new", path, overwrite: true);
    }

    private string[] Lines(string name)
    {
        string path = Path.Combine(_folder, name);
        if (!File.Exists(path))
            return [];
        string text = File.ReadAllText(path);
        // A line that is still being written does not count.
        return text[..(text.LastIndexOf('\n') + 1)].Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The PIDs of all readers that have started.</summary>
    public int[] Pids => [.. Lines("pids").Select(line => int.Parse(line, CultureInfo.InvariantCulture))];

    public int Asked(string what) => Lines("requests").Count(line => line == what);
}

internal static class Wait
{
    public static void Until(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), what);
            Thread.Sleep(5);
        }
    }

    public static void Gone(params int[] pids)
    {
        foreach (int pid in pids)
            Until(() => !Directory.Exists($"/proc/{pid}"), $"process {pid} is left behind");
    }
}

internal sealed class FakeClock : TimeProvider
{
    private static readonly long Base = System.GetTimestamp();
    public double Seconds;
    public override long TimestampFrequency => System.TimestampFrequency;
    public override long GetTimestamp() => Base + (long)(Seconds * TimestampFrequency);
}
