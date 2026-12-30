using System.Text;

namespace Processes.Core.Tests;

public class ProcFileTests
{
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    internal static string StatLine(int pid, string name, char state = 'S', int parent = 1, long user = 0, long system = 0, int threads = 1, long start = 100, long flags = 4194560) =>
        $"{pid} ({name}) {state} {parent} 1 1 0 -1 {flags} 1 2 3 4 {user} {system} 7 8 20 0 {threads} 0 {start} 1000 100 18446744073709551615 0 0\n";

    [Theory]
    [InlineData("bash")]
    [InlineData("a) (b")]
    [InlineData("x) S 2 (")]
    [InlineData("line\nbreak")]
    [InlineData("with space")]
    public void Stat_takes_the_name_between_the_first_and_the_last_parenthesis(string name)
    {
        var stat = ProcFile.ParseStat(Bytes(StatLine(7, name, 'R', 5, 30, 12, 4, 999)));

        Assert.Equal(new ProcFile.Stat(name, 'R', 5, 4194560, 42, 4, 999) { UserTicks = 30, SystemTicks = 12, Session = 1, Faults = 4 }, stat);
    }

    [Theory]
    [InlineData("")]
    [InlineData("7 bash S 1")]
    [InlineData("7 (bash) S 1 2")]
    public void Stat_that_is_cut_short_is_refused(string text) => Assert.Null(ProcFile.ParseStat(Bytes(text)));

    [Theory]
    [InlineData("100 50 20 1 0 30 0", 30 * 4096)]
    [InlineData("100 20 50 1 0 30 0", 0)]
    [InlineData("", 0)]
    public void Memory_is_resident_without_shared_and_never_below_zero(string text, long expected) =>
        Assert.Equal(expected, ProcFile.ParseStatm(Bytes(text), 4096));

    [Theory]
    [InlineData("", null)]
    [InlineData("\0\0\0", null)]
    [InlineData("a\0-b\0", "a|-b")]
    [InlineData("a\0\0b\0\0\0", "a||b")]
    [InlineData("nginx: worker process\0\0\0\0", "nginx: worker process")]
    [InlineData("cat\0/proc/1/stat:1 (x) S 2\n", "cat|/proc/1/stat:1 (x) S 2\n")]
    public void Cmdline_is_split_at_nuls(string text, string? expected) =>
        Assert.Equal(expected?.Split('|'), ProcFile.ParseCmdline(Bytes(text)));

    [Fact]
    public void Cmdline_that_is_not_utf8_does_not_throw()
    {
        var arguments = ProcFile.ParseCmdline([(byte)'a', 0xff, 0xc3, 0, (byte)'b']);

        Assert.Equal(["a\ufffd\ufffd", "b"], arguments);
    }

    [Fact]
    public void Cmdline_keeps_at_most_32768_characters_in_total()
    {
        var arguments = ProcFile.ParseCmdline(Bytes(new string('a', 30000) + "\0" + new string('é', 30000) + "\0last"))!;

        Assert.Equal([30000, 2768], arguments.Select(a => a.Length));
    }

    [Fact]
    public void Cmdline_is_not_cut_inside_a_surrogate_pair()
    {
        var arguments = ProcFile.ParseCmdline(Bytes(new string('a', 32767) + "\U0001F600"))!;

        Assert.Equal(32767, Assert.Single(arguments).Length);
    }

    [Theory]
    [InlineData("Name:\tx\nUid:\t1000\t33\t1000\t1000\n", 33u)]
    [InlineData("Name:\tUid: 5\nUid:\t1\t2\t3\t4\n", 2u)]
    [InlineData("Name:\tx\n", null)]
    public void The_user_is_the_effective_one(string status, uint? expected) => Assert.Equal(expected, ProcFile.ParseUid(Bytes(status)));

    [Theory]
    [InlineData("rchar: 9\nwchar: 9\nread_bytes: 100\nwrite_bytes: 20\ncancelled_write_bytes: 5\n", 120L)]
    [InlineData("rchar: 9\n", null)]
    public void Disk_is_read_plus_written_bytes(string io, long? expected) =>
        Assert.Equal(expected, ProcFile.ParseIo(Bytes(io)) is { } bytes ? bytes.Read + bytes.Written : null);

    [Fact]
    public void System_values_are_the_boot_time_the_processors_and_memory_in_bytes()
    {
        Assert.Equal((5000L, 2), ProcFile.ParseSystemStat(Bytes("cpu  1 2\ncpu0 1 2\ncpu1 1 2\nintr 1\nbtime 5000\n")));
        Assert.Equal(2048, ProcFile.ParseMemory(Bytes("MemTotal:        2 kB\n"), "MemTotal:"u8));
    }

    [Theory]
    [InlineData("0::/system.slice/nginx.service\n", "nginx")]
    [InlineData("0::/system.slice/docker.service/payload\n", "docker")]
    [InlineData("0::/a.service/b.service\n", "b")]
    [InlineData("0::/user.slice/user-1000.slice/user@1000.service/app.slice/app.scope\n", null)]
    [InlineData("0::/user.slice/user@1000.service/app.slice/pipewire.service\n", "pipewire")]
    [InlineData("0::/init.scope\n", null)]
    [InlineData("0::/\n", null)]
    [InlineData("12:cpu:/x.service\n1:name=systemd:/system.slice/cron.service\n", "cron")]
    [InlineData("1:name=systemd:/system.slice/old.service\n0::/system.slice/new.service\n", "new")]
    public void The_service_is_the_last_service_part_of_the_cgroup(string cgroup, string? expected) =>
        Assert.Equal(expected, ProcFile.ParseService(Bytes(cgroup)));

    [Fact]
    public void Only_listening_sockets_are_ports()
    {
        const string table = """
              sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode
               0: 00000000:0BB8 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 111 1 0 100 0 0 10 0
               1: 0100007F:1F90 0100007F:9466 01 00000000:00000000 00:00000000 00000000  1000        0 222 1 0 100 0 0 10 0
               2: 00000000000000000000000000000000:0050 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  0 0 333 1
            """;
        var ports = new Dictionary<long, int>();

        ProcFile.ParseListening(Bytes(table), ports);

        Assert.Equal(new Dictionary<long, int> { [111] = 3000, [333] = 80 }, ports);
    }

    [Theory]
    [InlineData("socket:[123]", 123L)]
    [InlineData("pipe:[123]", null)]
    [InlineData("/tmp/socket:[1]", null)]
    public void A_socket_link_gives_its_inode(string target, long? expected) => Assert.Equal(expected, ProcFile.ParseSocket(target));

    [Fact]
    public void Errors_of_a_process_that_ended_are_told_from_refusals()
    {
        Assert.True(LinuxProcesses.IsGone(new FileNotFoundException()));
        Assert.True(LinuxProcesses.IsGone(new DirectoryNotFoundException()));
        Assert.True(LinuxProcesses.IsGone(new IOException("x", 3)));
        Assert.False(LinuxProcesses.IsGone(new IOException("x", 5)));
        Assert.True(LinuxProcesses.IsRefused(new UnauthorizedAccessException()));
        Assert.True(LinuxProcesses.IsRefused(new IOException("x", 13)));
        Assert.True(LinuxProcesses.IsRefused(new IOException("x", 1)));
        Assert.False(LinuxProcesses.IsRefused(new IOException("x", 3)));
    }

    [Theory]
    [InlineData("VmHWM:\t 20 kB\nVmRSS:\t 10 kB\nVmSwap:\t 3 kB\n", 3072L, 20480L)]
    [InlineData("VmRSS:\t 10 kB\n", 0L, null)]
    [InlineData("Uid:\t1\t1\n", null, null)]
    public void Swap_is_zero_without_its_line_only_for_a_process_with_memory(string status, long? swap, long? peak) =>
        Assert.Equal((swap, peak), ProcFile.ParseStatusMemory(Bytes(status)));

    [Fact]
    public void Pressure_and_the_ends_for_want_of_memory_are_read_or_unknown()
    {
        var pressure = ProcFile.ParsePressure(Bytes("some avg10=1.50 avg60=0.25 avg300=0.00 total=2000000\nfull avg10=0.00 avg60=0.00 avg300=0.10 total=5\n"));

        Assert.Equal(new MemoryPressure(new(1.5, 0.25, 0, TimeSpan.FromSeconds(2)), new(0, 0, 0.1, TimeSpan.FromMicroseconds(5))), pressure);
        Assert.Null(ProcFile.ParsePressure(Bytes("some avg10=1.50 avg60=0.25 avg300=0.00 total=2000000\n")));
        Assert.Null(ProcFile.ParsePressure(Bytes("some avg10=x avg60=0 avg300=0 total=1\nfull avg10=0 avg60=0 avg300=0 total=1\n")));
        Assert.Null(ProcFile.ParsePressure([]));
        Assert.Equal(3, ProcFile.ParseOutOfMemoryEnds(Bytes("pgfault 9\noom_kill 3\n")));
        Assert.Null(ProcFile.ParseOutOfMemoryEnds(Bytes("pgfault 9\n")));
        Assert.Equal((true, false, null), (ProcFile.ParseCommitEnforced(Bytes("2\n")), ProcFile.ParseCommitEnforced(Bytes("0\n")),
            ProcFile.ParseCommitEnforced([])));
    }

    [Fact]
    public void Sizes_are_in_bytes()
    {
        Assert.Equal((100 * 4096L, 50 * 4096L), ProcFile.ParseSizes(Bytes("100 50 20 1 0 30 0"), 4096));
        Assert.Null(ProcFile.ParseSizes(Bytes("100"), 4096));
    }
}
