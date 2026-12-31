using System.Diagnostics;
using System.Globalization;

namespace Processes.Core.Tests;

// The reader of a distro, with a /bin/sh of this system as the current user for the distro.
public sealed class WslReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsl-reader-").FullName;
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

    private Process Start(string program, params string[] arguments)
    {
        var start = FakeWslHost.Command(program, arguments);
        start.RedirectStandardError = false;
        var child = Process.Start(start)!;
        _children.Add(child);
        return child;
    }

    private string Tool(string name, string body)
    {
        string bin = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName, path = Path.Combine(bin, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        if (OperatingSystem.IsLinux()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return bin;
    }

    private string Asked => Path.Combine(_folder, "asked");

    private int TimesAsked => File.Exists(Asked) ? File.ReadAllLines(Asked).Length : 0;

    // A grep that answers for /etc/passwd with these lines, to tell that the names come through the script.
    private void Passwd(params string[] lines)
    {
        string grep = File.Exists("/usr/bin/grep") ? "/usr/bin/grep" : "/bin/grep";
        File.WriteAllLines(Path.Combine(_folder, "passwd"), lines.Select(line => "/etc/passwd:" + line));
        Tool("grep", $"for last do :; done\nif [ \"$last\" = /etc/passwd ]; then echo x >> '{Asked}'; cat '{_folder}/passwd'; else exec {grep} \"$@\"; fi");
    }

    // The shell writes its PID down. The tools of the test's folder come before the system's.
    private ScriptProcesses Reader(string system = "fedora", TimeProvider? clock = null)
    {
        var reader = new ScriptProcesses(() =>
        {
            var start = FakeWslHost.Command("/bin/sh", ["-c", "echo $$ >> \"$0\"; exec /bin/sh -s", Path.Combine(_folder, "pids")]);
            start.Environment["PATH"] = Path.Combine(_folder, "bin") + ":" + Environment.GetEnvironmentVariable("PATH");
            return start;
        }, system)
        {
            Clock = clock ?? TimeProvider.System,
        };
        _readers.Add(reader);
        return reader;
    }

    private int Shell => int.Parse(File.ReadAllLines(Path.Combine(_folder, "pids"))[^1], CultureInfo.InvariantCulture);

    private static uint Uid() => ProcFile.ParseUid(File.ReadAllBytes("/proc/self/status"))!.Value;

    private static ProcessInfo Of(ProcessSnapshot snapshot, int pid) => Assert.Single(snapshot.Processes, p => p.Key.Pid == pid);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheKeysHaveTheDistrosNameAndTheReaderIsNotListed(bool readlink)
    {
        if (!OperatingSystem.IsLinux()) return;
        if (readlink) Tool("find", "exit 1");
        string broken = Path.Combine(_folder, "x\n99:stat (x");
        File.CreateSymbolicLink(broken, "/bin/sleep");
        var odd = Start(broken, "30");
        var reader = Reader();

        for (int i = 0; i < 2; i++)
        {
            var read = reader.Read(i == 1, default);
            Assert.All(read.Processes, p => Assert.Equal("fedora", p.Key.System));
            Assert.DoesNotContain(read.Processes, p => p.Key.Pid == Shell || p.ParentPid == Shell);
            // What started the shell stays.
            Assert.NotNull(Of(read, Environment.ProcessId).Program);
            var other = Of(read, odd.Id);
            Assert.Equal("x\n99:stat (x", other.Name);
            Assert.Equal(broken, other.Arguments![0]);

            Assert.NotNull(reader.ReadDetails(other.Key, default));
            Assert.Null(reader.ReadDetails(other.Key with { System = "" }, default));
            Assert.Null(reader.ReadDetails(other.Key with { System = "debian" }, default));
        }
    }

    [Fact]
    public void WithoutASystemTheReaderIsListedAsBefore()
    {
        if (!OperatingSystem.IsLinux()) return;
        Passwd($"someone:x:{Uid()}:0::/:/bin/sh");
        var read = Reader(system: "").Read(false, default);

        Assert.Equal("", Of(read, Shell).Key.System);
        Assert.Equal(Environment.UserName, Of(read, Environment.ProcessId).User);
        Assert.Equal(0, TimesAsked);
    }

    [Fact]
    public void TheUsersAreThoseOfTheDistrosPasswd()
    {
        if (!OperatingSystem.IsLinux()) return;
        Passwd("# comment:x:0:", "first:x:4000000:4000000::/:/bin/sh", $"someone:x:{Uid()}:0::/:/bin/sh", $"second:x:{Uid()}:0::/:/bin/sh");
        var child = Start("/bin/sleep", "30");
        var clock = new FakeClock();
        var reader = Reader(clock: clock);

        Assert.Equal("someone", Of(reader.Read(false, default), child.Id).User);
        Assert.Equal(1, TimesAsked);

        // Known names are not asked for again.
        clock.Seconds = 10;
        reader.Read(false, default);
        reader.Read(true, default);
        Assert.Equal(1, TimesAsked);
    }

    [Fact]
    public void AnUnknownUserIsItsNumberAndIsAskedForOnceForEachSlowRead()
    {
        if (!OperatingSystem.IsLinux()) return;
        Passwd("nobody-here:x:4000000:0::/:/bin/sh");
        var clock = new FakeClock();
        var reader = Reader(clock: clock);
        string uid = Uid().ToString(CultureInfo.InvariantCulture);

        Assert.Equal(uid, Of(reader.Read(false, default), Environment.ProcessId).User);
        int asked = TimesAsked;
        Assert.Equal(1, asked);

        // A new process has its slow values read, which is no slow read of the list.
        clock.Seconds = 2;
        var child = Start("/bin/sleep", "30");
        Assert.Equal(uid, Of(reader.Read(false, default), child.Id).User);
        Assert.Equal(1, TimesAsked);

        Passwd($"someone:x:{uid}:0::/:/bin/sh");
        clock.Seconds = 10;
        Assert.Equal("someone", Of(reader.Read(false, default), child.Id).User);
        Assert.Equal(2, TimesAsked);
    }

    [Fact]
    public void ThePasswdOfThisSystemIsReadForADistro()
    {
        if (!OperatingSystem.IsLinux()) return;
        var users = ProcFile.ParsePasswd(File.ReadAllBytes("/etc/passwd"));
        var user = Of(Reader().Read(false, default), Environment.ProcessId).User;
        Assert.Equal(users.GetValueOrDefault(Uid(), Uid().ToString(CultureInfo.InvariantCulture)), user);
    }

    [Fact]
    public void PasswdIsParsedLineByLine()
    {
        var users = ProcFile.ParsePasswd("root:x:0:0:root:/root:/bin/bash\n+nis\n#x:x:5:5\nbad\nshort:x:7\nnone:x:abc:1:\n:x:8:8:\nmé::1000:1000::/h:\ntoor:x:0:0:\nbig:x:4294967295:1:"u8);
        Assert.Equal(new Dictionary<uint, string> { [0] = "root", [1000] = "mé", [uint.MaxValue] = "big" }, users);
    }
}
