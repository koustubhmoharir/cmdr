using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit.Abstractions;

namespace Processes.Core.Tests;

// The script runs under /bin/sh as the current user, never under sudo. Only processes that a test starts are ever ended.
public sealed class ScriptProcessesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("script-processes-").FullName;
    private readonly List<Process> _children = [];
    private readonly List<ScriptProcesses> _readers = [];

    public void Dispose()
    {
        foreach (var reader in _readers) reader.Dispose();
        foreach (var child in _children)
        {
            if (!child.HasExited) child.Kill();
            child.WaitForExit(5000);
            child.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private static ProcessStartInfo Command(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        return start;
    }

    private ScriptProcesses Reader(Func<ProcessStartInfo>? command = null, TimeSpan? timeout = null, int? limit = null, TimeProvider? clock = null)
    {
        var reader = new ScriptProcesses(command ?? (() => Command("/bin/sh", "-s")))
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(8),
            Limit = limit ?? 64 * 1024 * 1024,
            Clock = clock ?? TimeProvider.System,
        };
        _readers.Add(reader);
        return reader;
    }

    // A shell that takes the script and answers as the body says.
    private Func<ProcessStartInfo> StandIn(string body, bool greet = true)
    {
        string path = Path.Combine(_folder, $"stand-in-{Guid.NewGuid():N}.sh");
        File.WriteAllText(path, "while IFS= read -r line; do [ \"$line\" = exit ] && break; done\nread -r brace\n"
            + (greet ? "echo 'cmdr-processes hz 100 page 4096 shell 0'\n" : "") + body + "\n");
        return () => Command("/bin/sh", path);
    }

    // A real reader that writes its PID down first.
    private (Func<ProcessStartInfo> Command, Func<int[]> Started) Counted()
    {
        string path = Path.Combine(_folder, $"pids-{Guid.NewGuid():N}");
        return (() => Command("/bin/sh", "-c", "echo $$ >> \"$0\"; exec /bin/sh -s", path),
            () => File.ReadAllLines(path).Select(line => int.Parse(line, CultureInfo.InvariantCulture)).ToArray());
    }

    private Process Start(string program, string[] arguments, string? folder = null, bool ready = false)
    {
        var start = Command(program, arguments);
        start.RedirectStandardError = false;
        if (folder != null) start.WorkingDirectory = folder;
        var child = Process.Start(start)!;
        _children.Add(child);
        if (ready) Assert.Equal("ready", child.StandardOutput.ReadLine());
        return child;
    }

    private static void Until(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), what);
            Thread.Sleep(10);
        }
    }

    private static void Gone(int pid) => Until(() => !Directory.Exists($"/proc/{pid}"), $"process {pid} is left behind");

    private static ProcessInfo Of(ProcessSnapshot snapshot, int pid) => Assert.Single(snapshot.Processes, p => p.Key.Pid == pid);

    private static void Same(ProcessInfo expected, ProcessInfo actual)
    {
        Assert.Equal(expected.Arguments, actual.Arguments);
        Assert.Equal(expected.Ports, actual.Ports);
        Assert.Equal(expected with { Arguments = null, Ports = [] }, actual with { Arguments = null, Ports = [] });
    }

    // find's -printf can be taken away, so that each link is read by readlink as in busybox.
    private Func<ProcessStartInfo> Shell(bool readlink)
    {
        if (!readlink) return () => Command("/bin/sh", "-s");
        string bin = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName, find = Path.Combine(bin, "find");
        File.WriteAllText(find, "#!/bin/sh\nexit 1\n");
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(find, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return () =>
        {
            var start = Command("/bin/sh", "-s");
            start.Environment["PATH"] = bin + ":" + Environment.GetEnvironmentVariable("PATH");
            return start;
        };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ItReadsWhatLinuxProcessesReads(bool readlink)
    {
        if (!OperatingSystem.IsLinux()) return;
        string odd = Directory.CreateDirectory(Path.Combine(_folder, "a\nb é")).FullName;
        var lines = Start("/bin/sh", ["-c", "echo ready; read line", "a\n99/stat:1 (x)\n"], odd, ready: true);
        string renamed = Path.Combine(_folder, "a) S 1 (b"), broken = Path.Combine(_folder, "x\n99:stat (x");
        File.CreateSymbolicLink(renamed, "/bin/sleep");
        File.CreateSymbolicLink(broken, "/bin/sleep");
        var parentheses = Start(renamed, ["30"]);
        var twoLines = Start(broken, ["30"]);
        string copied = Path.Combine(odd, "copy"), removed = Path.Combine(_folder, "removed");
        File.Copy("/bin/sleep", copied);
        File.Copy("/bin/sleep", removed);
        var program = Start(copied, ["30"]);
        var deleted = Start(removed, ["30"]);
        File.Delete(removed);
        var bytes = Start("/bin/sh", ["-c", "exec /bin/sh -c 'echo ready; read line' \"$(printf '\\377\\376x')\""], ready: true);
        var parent = Start("/bin/sh", ["-c", "sleep 0 & echo $!; exec sleep 30"]);
        int zombie = int.Parse(parent.StandardOutput.ReadLine()!, CultureInfo.InvariantCulture);
        Until(() => File.ReadAllText($"/proc/{zombie}/stat").Contains(") Z "), "no zombie");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Process[] children = [lines, parentheses, twoLines, program, deleted, bytes, parent];
            // Their processor time no longer changes once they wait.
            Thread.Sleep(100);

            var linux = new LinuxProcesses();
            var reader = Reader(Shell(readlink));
            var before = linux.Read(false, default);
            var read = reader.Read(false, default);
            var after = linux.Read(true, default);

            foreach (int pid in children.Select(child => child.Id).Append(zombie)) Same(Of(after, pid), Of(read, pid));
            Assert.Equal(["/bin/sh", "-c", "echo ready; read line", "a\n99/stat:1 (x)\n"], Of(read, lines.Id).Arguments);
            Assert.Equal("a) S 1 (b", Of(read, parentheses.Id).Name);
            Assert.Equal("x\n99:stat (x", Of(read, twoLines.Id).Name);
            Assert.Equal(copied, Of(read, program.Id).Program);
            Assert.Equal(removed, Of(read, deleted.Id).Program);
            Assert.True(Of(read, zombie).Exited);
            Assert.Null(Of(read, zombie).Arguments);

            var self = Of(read, Environment.ProcessId);
            var expected = Of(after, Environment.ProcessId);
            Assert.Contains(port, self.Ports);
            Assert.Contains(port, expected.Ports);
            Assert.Equal(expected.Arguments, self.Arguments);
            Assert.Equal((expected.Key, expected.Name, expected.Program, expected.User, expected.Service, expected.ParentPid, expected.StartTime),
                (self.Key, self.Name, self.Program, self.User, self.Service, self.ParentPid, self.StartTime));
            Assert.True(self.Memory > 0 && self.Disk != null);

            var lasting = before.Processes.Select(p => p.Key).Intersect(after.Processes.Select(p => p.Key)).ToList();
            Assert.Empty(lasting.Except(read.Processes.Select(p => p.Key)));
            foreach (var key in lasting)
            {
                var one = Of(after, key.Pid);
                var two = Of(read, key.Pid);
                Assert.Equal((one.User, one.Program, one.Service, one.Disk is null), (two.User, two.Program, two.Service, two.Disk is null));
            }

            Assert.Equal(after.MemoryTotal, read.MemoryTotal);
            Assert.Equal((after.System.SwapTotal, after.System.CommitLimit, after.System.Pressure is null, after.System.OutOfMemoryEnds, after.System.CommitEnforced),
                (read.System.SwapTotal, read.System.CommitLimit, read.System.Pressure is null, read.System.OutOfMemoryEnds, read.System.CommitEnforced));
            Assert.InRange(read.System.Threads!.Value, read.Processes.Sum(p => p.Threads), int.MaxValue);
            Assert.NotNull(self.PeakResident);
            Assert.Equal(after.Processors, read.Processors);
            Assert.InRange((after.At - read.At).TotalSeconds, 0, 8);

            foreach (var child in children)
            {
                var key = Of(read, child.Id).Key;
                var details = linux.ReadDetails(key, default)!;
                var same = reader.ReadDetails(key, default)!;
                Assert.Equal(details.Folder, same.Folder);
                Assert.Equal(details.Files, same.Files);
            }

            Assert.Equal(odd, reader.ReadDetails(Of(read, lines.Id).Key, default)!.Folder);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void DetailsAndTheFullReadCheckTheStartTime()
    {
        if (!OperatingSystem.IsLinux()) return;
        var child = Start("/bin/sleep", ["30"], _folder);
        var reader = Reader();
        var info = Of(reader.Read(false, default), child.Id);
        var bare = info with { Arguments = null, Program = null, User = null };

        var (full, details) = reader.ReadFull(bare, default)!.Value;
        Assert.Equal(["/bin/sleep", "30"], full.Arguments);
        Assert.Equal(info.Program, full.Program);
        Assert.Equal(info.User, full.User);
        Assert.Equal(_folder, details.Folder);
        Assert.NotEmpty(details.Files!);

        var other = info.Key with { Started = info.Key.Started + 1 };
        Assert.Null(reader.ReadDetails(other, default));
        Assert.Null(reader.ReadFull(info with { Key = other }, default));
        Assert.Null(reader.ReadDetails(info.Key with { System = "distro" }, default));

        child.Kill();
        child.WaitForExit();
        Assert.Null(reader.ReadDetails(info.Key, default));
        Assert.Null(reader.ReadFull(info, default));

        // What is refused stays null, as with the files of another user.
        var first = reader.Read(false, default).Processes.FirstOrDefault(p => p.Key.Pid == 1);
        if (first != null && Environment.UserName != "root" && first.User != Environment.UserName)
            Assert.Equal(new ProcessDetails(null, null), reader.ReadDetails(first.Key, default));
    }

    private sealed class ManualClock : TimeProvider
    {
        private static readonly long Base = System.GetTimestamp();
        public double Seconds;
        public override long TimestampFrequency => System.TimestampFrequency;
        public override long GetTimestamp() => Base + (long)(Seconds * TimestampFrequency);
    }

    [Fact]
    public void SlowValuesAreReadAtOnceForWhatIsNewAndOtherwiseLater()
    {
        if (!OperatingSystem.IsLinux()) return;
        var clock = new ManualClock();
        var reader = Reader(clock: clock);
        reader.Read(false, default);

        // The same name with other arguments, and then another name.
        var child = Start("/bin/sh", ["-c",
            "echo ready; read a; exec /bin/sh -c 'echo ready; read b; exec sleep 30' second", "first"], ready: true);
        Assert.Contains("first", Of(reader.Read(false, default), child.Id).Arguments!);

        child.StandardInput.WriteLine();
        Assert.Equal("ready", child.StandardOutput.ReadLine());
        clock.Seconds = 9;
        Assert.Contains("first", Of(reader.Read(false, default), child.Id).Arguments!);
        clock.Seconds = 10;
        Assert.Contains("second", Of(reader.Read(false, default), child.Id).Arguments!);

        child.StandardInput.WriteLine();
        Until(() => File.ReadAllText($"/proc/{child.Id}/comm") == "sleep\n", "no exec");
        Assert.Equal(["sleep", "30"], Of(reader.Read(false, default), child.Id).Arguments);
    }

    [Fact]
    public void EverythingReadsTheSlowValuesAgain()
    {
        if (!OperatingSystem.IsLinux()) return;
        var reader = Reader(clock: new ManualClock());
        var child = Start("/bin/sh", ["-c", "echo ready; read a; exec /bin/sh -c 'echo ready; read b' second", "first"], ready: true);
        Assert.Contains("first", Of(reader.Read(false, default), child.Id).Arguments!);
        child.StandardInput.WriteLine();
        Assert.Equal("ready", child.StandardOutput.ReadLine());
        Assert.Contains("first", Of(reader.Read(false, default), child.Id).Arguments!);
        Assert.Contains("second", Of(reader.Read(true, default), child.Id).Arguments!);
    }

    [Theory]
    [InlineData("echo 'sudo: a password is required' >&2; exit 1", false, "sudo: a password is required", 1)]
    [InlineData("exit 7", true, "", 7)]
    [InlineData("echo rubbish; while read -r x; do :; done", false, "", null)]
    [InlineData("read -r what token; echo junk; echo \"=$token\"; while read -r x; do :; done", true, "", null)]
    [InlineData("read -r what token; echo '12/unknown:x'; echo \"=$token\"; while read -r x; do :; done", true, "", null)]
    public void AReaderThatFailsSaysWhy(string body, bool greet, string error, int? code)
    {
        if (!OperatingSystem.IsLinux()) return;
        var reader = Reader(StandIn(body, greet));
        var failure = Assert.Throws<ProcessReaderException>(() => reader.Read(false, default));
        Assert.Equal(error, failure.Error);
        Assert.Equal(code, failure.ExitCode);
    }

    [Theory]
    [InlineData("while read -r x; do :; done")]
    // Lines that look like an end, but not with the token of the request.
    [InlineData("read -r what token; echo '=0123'; echo \"x:=$token\"; while read -r x; do :; done")]
    public void AReaderThatDoesNotAnswerIsGivenUp(string body)
    {
        if (!OperatingSystem.IsLinux()) return;
        var reader = Reader(StandIn(body), timeout: TimeSpan.FromMilliseconds(500));
        var failure = Assert.Throws<ProcessReaderException>(() => reader.Read(false, default));
        Assert.Contains("did not answer within 0.5 seconds", failure.Message);
    }

    [Fact]
    public void AnAnswerHasALimit()
    {
        if (!OperatingSystem.IsLinux()) return;
        var reader = Reader(limit: 1000);
        var failure = Assert.Throws<ProcessReaderException>(() => reader.Read(false, default));
        Assert.Contains("too long", failure.Message);
    }

    [Fact]
    public void AReaderThatCannotStartIsAFailure()
    {
        if (!OperatingSystem.IsLinux()) return;
        var reader = Reader(() => Command(Path.Combine(_folder, "nothing")));
        Assert.Throws<ProcessReaderException>(() => reader.Read(false, default));
    }

    [Fact]
    public void ACancelledReadEndsItsReaderAndTheNextStartsAnother()
    {
        if (!OperatingSystem.IsLinux()) return;
        string asked = Path.Combine(_folder, "asked");
        var silent = StandIn($"echo $$ > '{asked}'; while read -r x; do :; done");
        int starts = 0;
        var reader = Reader(() => ++starts == 1 ? silent() : Command("/bin/sh", "-s"));
        using var cancel = new CancellationTokenSource();
        var read = Task.Run(() => reader.Read(false, cancel.Token));
        Until(() => File.Exists(asked) && File.ReadAllText(asked).EndsWith('\n'), "no request");

        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => read.GetAwaiter().GetResult());
        Gone(int.Parse(File.ReadAllText(asked), CultureInfo.InvariantCulture));
        Assert.NotEmpty(reader.Read(false, default).Processes);
        Assert.Equal(2, starts);
    }

    [Fact]
    public void DisposingEndsTheReaderAlsoDuringARead()
    {
        if (!OperatingSystem.IsLinux()) return;
        var (command, started) = Counted();
        var reader = Reader(command);
        reader.Read(false, default);
        reader.Read(false, default);
        reader.ReadDetails(new ProcessKey("", Environment.ProcessId, 0), default);
        int pid = Assert.Single(started());

        // It waits for requests without using the processor.
        long Ticks() => ProcFile.ParseStat(File.ReadAllBytes($"/proc/{pid}/stat"))!.Value.CpuTicks;
        long ticks = Ticks();
        Thread.Sleep(300);
        Assert.Equal(ticks, Ticks());

        reader.Dispose();
        Gone(pid);
        Assert.Throws<ObjectDisposedException>(() => reader.Read(false, default));

        var waiting = Reader(StandIn("while read -r x; do :; done"));
        var read = Task.Run(() => waiting.Read(false, default));
        Thread.Sleep(200);
        waiting.Dispose();
        Assert.ThrowsAny<ObjectDisposedException>(() => read.GetAwaiter().GetResult());
    }

    // As when termex is killed: nothing is asked of the shell, its input just closes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheScriptEndsWithItsInput(bool duringAnAnswer)
    {
        if (!OperatingSystem.IsLinux()) return;
        var shell = Process.Start(Command("/bin/sh", "-s"))!;
        _children.Add(shell);
        shell.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(ScriptProcesses.Script.ReplaceLineEndings("\n")));
        shell.StandardInput.BaseStream.Flush();
        Assert.StartsWith("cmdr-processes hz ", shell.StandardOutput.ReadLine());
        if (duringAnAnswer)
        {
            shell.StandardInput.BaseStream.Write("slow t all\n"u8);
            shell.StandardInput.BaseStream.Flush();
            shell.StandardOutput.Close();
        }

        shell.StandardInput.Close();
        Assert.True(shell.WaitForExit(5000), "The shell still runs.");
    }

    [Fact]
    public void SudoNeverAsks()
    {
        var start = ScriptProcesses.Sudo();
        Assert.Equal("/usr/bin/sudo", start.FileName);
        Assert.Equal(["-n", "/bin/sh", "-s"], start.ArgumentList);
        Assert.Equal("C", start.Environment["LC_ALL"]);
        Assert.True(start.RedirectStandardInput && start.RedirectStandardOutput && start.RedirectStandardError);
    }

    [Fact]
    public void TheTimesOfAReadAreMeasured()
    {
        if (!OperatingSystem.IsLinux()) return;
        var linux = new LinuxProcesses();
        var reader = Reader();
        linux.Read(false, default);
        reader.Read(false, default);

        double Median(IProcessSource source, bool everything, out int processes)
        {
            var times = new List<double>();
            processes = 0;
            for (int i = 0; i < 7; i++)
            {
                var clock = Stopwatch.StartNew();
                processes = source.Read(everything, default).Processes.Count;
                times.Add(clock.Elapsed.TotalMilliseconds);
            }

            times.Sort();
            return times[times.Count / 2];
        }

        foreach (bool everything in (bool[])[false, true])
        {
            double direct = Median(linux, everything, out int count), script = Median(reader, everything, out _);
            output.WriteLine($"{(everything ? "everything (fast, slow all, net)" : "fast")}: LinuxProcesses {direct:0.0} ms, "
                + $"ScriptProcesses {script:0.0} ms, {count} processes");
            Assert.InRange(script, 0, 3000);
        }
    }
}
