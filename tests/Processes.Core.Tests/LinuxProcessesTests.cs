using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Processes.Core.Tests;

public sealed partial class LinuxProcessesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("proc-test-").FullName;
    private readonly List<string> _closed = [];

    // The fake tree needs links and modes.
    private static bool Skip => !OperatingSystem.IsLinux();

    public LinuxProcessesTests()
    {
        Write("stat", "cpu  1\ncpu0 1\ncpu1 1\nbtime 1000000\n");
        Write("meminfo", "MemTotal: 1000 kB\nMemAvailable: 400 kB\n");
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (string path in _closed)
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.Delete(_root, recursive: true);
    }

    private string Full(string path) => Path.Combine(_root, path);

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        File.WriteAllText(Full(path), text);
    }

    private void Link(string path, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!);
        File.Delete(Full(path));
        File.CreateSymbolicLink(Full(path), target);
    }

    private bool Refuse(string path)
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
            return false;

        File.SetUnixFileMode(Full(path), UnixFileMode.None);
        _closed.Add(Full(path));
        return true;
    }

    private void Process(int pid, int parent = 1, string name = "app", char state = 'S', long start = 250, string cmdline = "app\0-x\0", long flags = 4194560)
    {
        Write($"{pid}/stat", ProcFileTests.StatLine(pid, name, state, parent, 150, 50, 3, start, flags));
        Write($"{pid}/statm", "100 30 10 0 0 0 0\n");
        Write($"{pid}/cmdline", cmdline);
        Write($"{pid}/status", "Name:\tx\nUid:\t4000000000\t4000000000\t0\t0\n");
        Write($"{pid}/io", "read_bytes: 5\nwrite_bytes: 6\n");
        Write($"{pid}/cgroup", "0::/system.slice/web.service\n");
    }

    private void Listen(int pid, int descriptor, int inode, int port, string space = "net:[1]")
    {
        Link($"{pid}/fd/{descriptor}", $"socket:[{inode}]");
        Link($"{pid}/ns/net", space);
        Write($"{pid}/net/tcp", $"header\n 0: 00000000:{port:X4} 00000000:0000 0A 00:00 00:00 0 0 0 {inode} 1\n");
    }

    private ProcessSnapshot Read(LinuxProcesses? source = null, bool everything = false) =>
        (source ?? new LinuxProcesses(_root)).Read(everything, CancellationToken.None);

    [Fact]
    public void A_process_is_read_from_its_files()
    {
        if (Skip)
            return;
        Process(10);
        Link("10/exe", "/usr/bin/app (deleted)");

        var snapshot = Read();

        var info = Assert.Single(snapshot.Processes);
        Assert.Equal(new ProcessKey("", 10, 250), info.Key);
        Assert.Equal(1, info.ParentPid);
        Assert.Equal("app", info.Name);
        Assert.Equal(["app", "-x"], info.Arguments);
        Assert.Equal("/usr/bin/app", info.Program);
        Assert.Equal("4000000000", info.User);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1000000).AddSeconds(2.5), info.StartTime);
        Assert.Equal(TimeSpan.FromSeconds(2), info.Cpu);
        Assert.Equal(20 * Environment.SystemPageSize, info.Memory);
        Assert.Equal(11, info.Disk);
        Assert.Equal(3, info.Threads);
        Assert.Equal("web", info.Service);
        Assert.Empty(info.Ports);
        Assert.Equal(2, snapshot.Processors);
        Assert.Equal(1000 * 1024, snapshot.MemoryTotal);
        Assert.Equal(600 * 1024, snapshot.MemoryUsed);
    }

    [Fact]
    public void A_file_longer_than_the_read_buffer_is_read_in_full()
    {
        if (Skip)
            return;
        Process(10, cmdline: new string('a', 20000) + "\0" + new string('b', 9000) + "\0");

        Assert.Equal([20000, 9000], Assert.Single(Read().Processes).Arguments!.Select(a => a.Length));
    }

    [Fact]
    public void Kernel_threads_are_known_by_their_flag_and_left_out_with_other_folders()
    {
        if (Skip)
            return;
        Process(2);
        Process(3, parent: 2);
        Process(4, parent: 3, flags: 0x00200000 | 0x40);
        Write("self/stat", "x");

        Assert.Equal([2, 3], Read().Processes.Select(p => p.Key.Pid));
    }

    // Changes everything about the process but its name and start.
    private void Change(int pid)
    {
        Write($"{pid}/cmdline", "other\0");
        Write($"{pid}/status", "Uid:\t1\t4000000001\t0\t0\n");
        Write($"{pid}/cgroup", "0::/system.slice/db.service\n");
        Write($"{pid}/statm", "300 200 30 0 0 0 0\n");
        Write($"{pid}/io", "read_bytes: 50\nwrite_bytes: 60\n");
        Link($"{pid}/exe", "/usr/bin/other");
    }

    private static (string, string?, string?, string?) Rare(ProcessInfo info) =>
        (string.Join(' ', info.Arguments ?? []), info.Program, info.User, info.Service);

    [Theory]
    [InlineData("10 seconds")]
    [InlineData("everything")]
    [InlineData("another name")]
    public void What_rarely_changes_is_read_again_only_later(string when)
    {
        if (Skip)
            return;
        var clock = new ManualClock();
        var source = new LinuxProcesses(_root) { Clock = clock };
        Process(10);
        Link("10/exe", "/usr/bin/app");
        var first = Rare(Read(source).Processes[0]);
        Assert.Equal(("app -x", "/usr/bin/app", "4000000000", "web"), first);

        Change(10);
        clock.Seconds = 9;
        var second = Read(source).Processes[0];
        Assert.Equal(first, Rare(second));
        Assert.Equal((110L, 170 * Environment.SystemPageSize), (second.Disk, second.Memory));

        if (when == "10 seconds")
            clock.Seconds = 10;
        if (when == "another name")
            Write("10/stat", ProcFileTests.StatLine(10, "other", start: 250));

        var third = Read(source, everything: when == "everything").Processes[0];

        Assert.Equal(("other", "/usr/bin/other", "4000000001", "db"), Rare(third));
    }

    [Fact]
    public void A_process_that_becomes_a_zombie_loses_its_arguments_at_once()
    {
        if (Skip)
            return;
        var source = new LinuxProcesses(_root) { Clock = new ManualClock() };
        Process(10);
        Read(source);
        Process(10, state: 'Z');

        Assert.Null(Read(source).Processes[0].Arguments);
    }

    [Fact]
    public void A_refused_io_file_is_not_opened_again_before_the_next_slow_read()
    {
        if (Skip)
            return;
        var clock = new ManualClock();
        var source = new LinuxProcesses(_root) { Clock = clock };
        Process(10);
        if (OperatingSystem.IsWindows() || !Refuse("10/io"))
            return;
        Assert.Null(Read(source).Processes[0].Disk);

        File.SetUnixFileMode(Full("10/io"), UnixFileMode.UserRead);
        clock.Seconds = 9;
        Assert.Null(Read(source).Processes[0].Disk);
        clock.Seconds = 10;
        Assert.Equal(11, Read(source).Processes[0].Disk);
    }

    [Fact]
    public void A_zombie_is_kept_without_arguments()
    {
        if (Skip)
            return;
        Process(10, state: 'Z', cmdline: "left\0");

        Assert.Null(Assert.Single(Read().Processes).Arguments);
    }

    [Theory]
    [InlineData("stat")]
    [InlineData("statm")]
    [InlineData("cmdline")]
    [InlineData("status")]
    public void A_process_that_ends_between_its_files_is_left_out(string missing)
    {
        if (Skip)
            return;
        Process(10);
        Process(11);
        File.Delete(Full("10/" + missing));

        Assert.Equal(11, Assert.Single(Read().Processes).Key.Pid);
    }

    [Theory]
    [InlineData("io")]
    [InlineData("cgroup")]
    public void A_file_that_the_kernel_does_not_have_gives_no_value(string missing)
    {
        if (Skip)
            return;
        Process(10);
        File.Delete(Full("10/" + missing));

        var info = Assert.Single(Read().Processes);

        Assert.Equal(missing == "io" ? null : 11, info.Disk);
        Assert.Equal(missing == "cgroup" ? null : "web", info.Service);
    }

    [Theory]
    [InlineData("statm")]
    [InlineData("cmdline")]
    [InlineData("status")]
    [InlineData("io")]
    [InlineData("cgroup")]
    [InlineData("fd")]
    public void A_refused_file_gives_no_value_and_keeps_the_process(string refused)
    {
        if (Skip)
            return;
        Process(10);
        Listen(10, 3, 99, 80);
        if (!Refuse("10/" + refused))
            return;

        var info = Assert.Single(Read().Processes);

        Assert.Equal(refused == "statm" ? 0 : 20 * Environment.SystemPageSize, info.Memory);
        Assert.Equal(refused == "cmdline", info.Arguments is null);
        Assert.Equal(refused == "status", info.User is null);
        Assert.Equal(refused == "io", info.Disk is null);
        Assert.Equal(refused == "cgroup", info.Service is null);
        Assert.Equal(refused == "fd", info.Ports.Count == 0);
    }

    [Fact]
    public void A_missing_or_unreadable_root_is_an_error()
    {
        if (Skip)
            return;
        Assert.ThrowsAny<IOException>(() => Read(new LinuxProcesses(Full("nowhere"))));
        if (Refuse("."))
            Assert.ThrowsAny<Exception>(() => Read());
    }

    [Fact]
    public void Ports_come_from_every_network_namespace_sorted_and_once()
    {
        if (Skip)
            return;
        Process(10);
        Process(11);
        Listen(10, 3, 100, 8080);
        Link("10/fd/4", "socket:[101]");
        Link("10/fd/5", "socket:[100]");
        Listen(11, 3, 101, 22, "net:[2]");

        var ports = Read().Processes.Select(p => p.Ports).ToList();

        Assert.Equal([22, 8080], ports[0]);
        Assert.Equal([22], ports[1]);
    }

    [Fact]
    public void Ports_and_services_are_read_again_after_10_seconds_or_when_asked_and_for_new_processes()
    {
        if (Skip)
            return;
        var clock = new ManualClock();
        var source = new LinuxProcesses(_root) { Clock = clock };
        Process(10);
        Listen(10, 3, 100, 80);
        Assert.Equal([80], Read(source).Processes[0].Ports);

        void Change(int port, string service)
        {
            Listen(10, 3, 100, port);
            Write("10/cgroup", $"0::/system.slice/{service}.service\n");
        }

        Change(81, "b");
        Process(11);
        Listen(11, 3, 200, 90, "net:[2]");
        clock.Seconds = 9;
        var second = Read(source);
        Assert.Equal([80], second.Processes[0].Ports);
        Assert.Equal("web", second.Processes[0].Service);
        Assert.Equal([90], second.Processes[1].Ports);
        Assert.Equal("web", second.Processes[1].Service);
        Assert.Equal(9, (second.At - Read(new LinuxProcesses(_root) { Clock = new ManualClock() }).At).TotalSeconds, 3);

        clock.Seconds = 10;
        var third = Read(source);
        Assert.Equal([81], third.Processes[0].Ports);
        Assert.Equal("b", third.Processes[0].Service);

        Change(82, "c");
        clock.Seconds = 11;
        Assert.Equal([81], Read(source).Processes[0].Ports);
        Assert.Equal([82], Read(source, everything: true).Processes[0].Ports);

        // Another process has the PID now: nothing is kept from the one before.
        Change(83, "d");
        Process(10, start: 999);
        Write("10/cgroup", "0::/system.slice/e.service\n");
        Assert.Equal("e", Read(source).Processes[0].Service);
    }

    private sealed class ManualClock : TimeProvider
    {
        public double Seconds;

        public override long TimestampFrequency => System.TimestampFrequency;

        public override long GetTimestamp() => _base + (long)(Seconds * TimestampFrequency);

        private static readonly long _base = System.GetTimestamp();
    }

    [Fact]
    public void Details_have_the_folder_and_the_files_in_the_order_of_their_numbers()
    {
        if (Skip)
            return;
        Process(10);
        Link("10/cwd", "/srv");
        Link("10/fd/10", "/b");
        Link("10/fd/2", "/a");
        Link("10/fd/3", "socket:[5]");
        Link("10/fd/11", "/a");

        var details = new LinuxProcesses(_root).ReadDetails(new ProcessKey("", 10, 250), CancellationToken.None)!;

        Assert.Equal("/srv", details.Folder);
        Assert.Equal(["/a", "socket:[5]", "/b"], details.Files);
    }

    [Fact]
    public void Details_that_are_refused_are_null()
    {
        if (Skip)
            return;
        Process(10);
        Directory.CreateDirectory(Full("10/fd"));
        if (!Refuse("10/fd"))
            return;

        var details = new LinuxProcesses(_root).ReadDetails(new ProcessKey("", 10, 250), CancellationToken.None);

        Assert.Equal(new ProcessDetails(null, null), details);
    }

    [Theory]
    [InlineData(249)]
    [InlineData(0)]
    public void Details_of_a_process_that_ended_are_null(long started)
    {
        if (Skip)
            return;
        Process(10);
        var source = new LinuxProcesses(_root);

        Assert.Null(source.ReadDetails(new ProcessKey("", 10, started), CancellationToken.None));
        Assert.Null(source.ReadDetails(new ProcessKey("", 11, 250), CancellationToken.None));
    }

    [Fact]
    public void Details_are_dropped_when_the_pid_changes_owner_while_they_are_read()
    {
        if (Skip)
            return;
        Process(10);
        var source = new LinuxProcesses(_root) { DetailsRead = () => Process(10, start: 300) };

        Assert.Null(source.ReadDetails(new ProcessKey("", 10, 250), CancellationToken.None));
    }

    [Fact]
    public void This_process_is_found_with_its_arguments_and_user()
    {
        if (Skip)
            return;
        var info = Assert.Single(Read(new LinuxProcesses()).Processes, p => p.Key.Pid == Environment.ProcessId);

        Assert.Equal(File.ReadAllText("/proc/self/cmdline").TrimEnd('\0').Split('\0'), info.Arguments);
        Assert.Equal(Environment.UserName, info.User);
        Assert.Equal(Environment.ProcessPath, info.Program);
        Assert.InRange(info.StartTime!.Value, System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime().AddSeconds(-2),
            DateTimeOffset.UtcNow.AddSeconds(2));
    }

    [Fact]
    public void A_port_that_this_process_listens_on_is_among_its_ports()
    {
        if (Skip)
            return;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var info = Read(new LinuxProcesses()).Processes.Single(p => p.Key.Pid == Environment.ProcessId);

            Assert.Contains(((IPEndPoint)listener.LocalEndpoint).Port, info.Ports);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void A_started_child_has_this_parent_and_is_gone_after_it_is_killed()
    {
        if (Skip)
            return;
        var source = new LinuxProcesses();
        using var child = System.Diagnostics.Process.Start(new ProcessStartInfo("sleep", "30"))!;
        ProcessKey key;
        try
        {
            var info = Read(source).Processes.Single(p => p.Key.Pid == child.Id);
            key = info.Key;
            Assert.Equal(Environment.ProcessId, info.ParentPid);
            Assert.NotNull(source.ReadDetails(key, CancellationToken.None)!.Folder);
        }
        finally
        {
            child.Kill();
            child.WaitForExit();
        }

        Assert.DoesNotContain(Read(source).Processes, p => p.Key == key);
        Assert.Null(source.ReadDetails(key, CancellationToken.None));
    }

    [Fact]
    public void The_other_values_of_a_process_and_the_system_are_read()
    {
        if (Skip)
            return;
        Process(10);
        Process(2, flags: 0x00200000);
        Write("10/status", "Uid:\t1\t1\nVmHWM:\t 90 kB\nVmRSS:\t 80 kB\nVmSwap:\t 7 kB\n");
        Write("meminfo", "MemTotal: 1000 kB\nMemAvailable: 400 kB\nBuffers: 1 kB\nCached: 2 kB\nSReclaimable: 3 kB\n"
            + "SwapTotal: 10 kB\nSwapFree: 4 kB\nCommitted_AS: 5 kB\nCommitLimit: 6 kB\n");
        Write("vmstat", "oom_kill 2\n");
        Write("sys/vm/overcommit_memory", "2\n");
        Write("pressure/memory", "some avg10=1.00 avg60=2.00 avg300=3.00 total=4\nfull avg10=0.00 avg60=0.00 avg300=0.00 total=0\n");

        var snapshot = Read();
        var info = Assert.Single(snapshot.Processes);
        long page = Environment.SystemPageSize;

        Assert.Equal((30 * page, 100 * page), (info.Resident, info.Virtual));
        Assert.Equal((90 * 1024L, 7 * 1024L), (info.PeakResident, info.Swap));
        Assert.Equal((4L, 0, 1), (info.PageFaults, info.Priority, info.Session));
        Assert.Equal((TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(0.5)), (info.UserTime, info.KernelTime));
        Assert.Equal((5L, 6L), (info.Read, info.Written));
        Assert.False(snapshot.DiskIsAllIo);
        Assert.Equal(new SystemFigures
        {
            Buffers = 1024, Cache = 2048, Reclaimable = 3072, SwapTotal = 10240, SwapUsed = 6144, CommitUsed = 5120, CommitLimit = 6144,
            CommitEnforced = true,
            OutOfMemoryEnds = 2, Threads = 6, Pressure = new(new(1, 2, 3, TimeSpan.FromMicroseconds(4)), new(0, 0, 0, TimeSpan.Zero)),
        }, snapshot.System);
    }

    [Fact]
    public void What_the_system_does_not_say_is_unknown()
    {
        if (Skip)
            return;
        Process(10);
        File.Delete(Full("10/io"));

        var snapshot = Read();
        var info = Assert.Single(snapshot.Processes);

        Assert.Equal((null, null, null, null), (info.Swap, info.PeakResident, info.Read, info.Commit));
        Assert.Equal(new SystemFigures { Threads = 3 }, snapshot.System);
    }

    [Fact]
    public void A_started_process_has_the_values_of_its_files_in_proc()
    {
        if (Skip)
            return;
        using var child = System.Diagnostics.Process.Start(new ProcessStartInfo("sleep", "30"))!;
        try
        {
            var clock = Stopwatch.StartNew();
            while (!File.ReadAllText($"/proc/{child.Id}/stat").Contains("(sleep) S "))
            {
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "sleep does not wait");
                Thread.Sleep(10);
            }

            var info = Read(new LinuxProcesses()).Processes.Single(p => p.Key.Pid == child.Id);
            string text = File.ReadAllText($"/proc/{child.Id}/stat");
            string[] stat = text[(text.LastIndexOf(')') + 2)..].Split(' ');
            var status = File.ReadAllLines($"/proc/{child.Id}/status").Select(line => line.Split(':', 2)).ToDictionary(p => p[0], p => p[1].Trim());
            long Kilobytes(string name) => long.Parse(status[name].Split(' ')[0]) * 1024;

            Assert.Equal(long.Parse(stat[20]), info.Virtual);
            Assert.InRange(info.Resident!.Value, 1, info.PeakResident!.Value * 2);
            Assert.Equal((Kilobytes("VmHWM"), Kilobytes("VmSwap")), (info.PeakResident, info.Swap));
            Assert.Equal((int.Parse(stat[3]), int.Parse(stat[16])), (info.Session, info.Priority));
            Assert.Equal(long.Parse(stat[7]) + long.Parse(stat[9]), info.PageFaults);
            Assert.Equal(info.Cpu, info.UserTime + info.KernelTime);
            Assert.Equal(info.Disk, info.Read + info.Written);
        }
        finally
        {
            child.Kill();
            child.WaitForExit();
        }
    }
}
