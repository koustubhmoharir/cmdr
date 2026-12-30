using static Processes.Core.Tests.WindowsBuffers;

namespace Processes.Core.Tests;

/// <summary>What <see cref="WindowsProcesses"/> does with the calls, on every system.</summary>
public sealed class WindowsSourceTests
{
    private sealed class Fake
    {
        public long Created = 100;
        public string? Command = "app.exe -x";
        public byte[]? Sid = [1, 1, 0, 0, 0, 0, 0, 5, 18, 0, 0, 0];
        public string? Program = @"C:\app.exe";
        public string? Folder = @"C:\work";
        public bool Refused, Gone, Ended;
    }

    private sealed class FakeSystem : IWindowsSystem
    {
        public readonly Dictionary<int, Fake> Processes = [];
        public readonly List<string> Calls = [];
        public int Open_;
        public (string, string)? Name = ("WORK", "joe");
        public string? DevicePath = @"\Device\HarddiskVolume2\other.exe";
        public bool NoServices, NoPorts, RefuseMemory;
        public int Port = 80;
        public Action? Opening;

        public string ComputerName => "HOME";

        public WindowsBuffer ProcessList() => Buffer(WindowsBuffers.ProcessEntries(
            [.. Processes.Select(p => (p.Key, 4, p.Value.Created, (string?)$"p{p.Key}.exe"))]));

        public IWindowsProcess? Open(int pid, bool memory, out bool gone)
        {
            Calls.Add($"open {pid}{(memory ? " memory" : "")}");
            Opening?.Invoke();
            var fake = Processes.GetValueOrDefault(pid);
            gone = fake is null || fake.Gone;
            if (gone || fake!.Refused || (memory && RefuseMemory))
                return null;

            Open_++;
            return new Handle(this, fake, memory);
        }

        public string? ImagePath(int pid)
        {
            Calls.Add($"image {pid}");
            return DevicePath;
        }

        public int Processors() => 128;

        public ReadOnlySpan<byte> MemoryStatus()
        {
            var status = new byte[64];
            Put(status, 8, 1000L);
            Put(status, 16, 400L);
            return status;
        }

        public ReadOnlySpan<byte> Performance() => default;

        public WindowsBuffer? PageFiles() => null;

        public IReadOnlyList<(WindowsBuffer Buffer, int Count)>? Services()
        {
            Calls.Add("services");
            var (bytes, count) = WindowsBuffers.Services((1, "b"), (1, "A"));
            return NoServices ? null : [(Buffer(bytes), count)];
        }

        public byte[]? Listeners(bool v6) => NoPorts ? null : WindowsBuffers.Listeners(v6, (v6 ? 443 : Port, 1));

        public IReadOnlyList<(string Drive, string Device)> Drives() => [("E:", @"\Device\HarddiskVolume2")];

        public (string Domain, string Name)? Account(byte[] sid)
        {
            Calls.Add("account");
            return Name;
        }

        public IReadOnlyList<string> WindowTitles(int pid) => ["A window"];

        private sealed class Handle(FakeSystem system, Fake fake, bool memory) : IWindowsProcess
        {
            public void Dispose() => system.Open_--;
            public long? CreateTime() => fake.Created;
            public bool Ended() => fake.Ended;
            public string? CommandLine()
            {
                system.Calls.Add("command");
                return fake.Command;
            }

            public byte[]? UserSid() => fake.Sid;
            public string? ImagePath() => fake.Program;
            public string? WorkingFolder() => memory ? fake.Folder : null;
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        public double Seconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => (long)(Seconds * 1000);
    }

    private readonly FakeSystem _system = new();
    private readonly ManualClock _clock = new();
    private readonly List<Action> _lookups = [];

    private WindowsProcesses Source() => new(_system) { Clock = _clock, Background = _lookups.Add };

    private static ProcessSnapshot Read(WindowsProcesses source, bool everything = false) => source.Read(everything, default);

    private int Count(string call) => _system.Calls.Count(c => c == call);

    [Fact]
    public void A_process_has_what_the_list_and_its_opening_say()
    {
        _system.Processes[1] = new Fake();

        var snapshot = Read(Source());

        var info = Assert.Single(snapshot.Processes);
        Assert.Equal(new ProcessKey("", 1, 100), info.Key);
        Assert.Equal("p1.exe", info.Name);
        Assert.Equal("app.exe -x", info.CommandLine);
        Assert.Equal(["app.exe", "-x"], info.Arguments);
        Assert.Equal(@"C:\app.exe", info.Program);
        Assert.Equal("S-1-5-18", info.User);
        Assert.Equal("A, b", info.Service);
        Assert.Equal([80, 443], info.Ports);
        Assert.Equal((128, 600L, 1000L, true), (snapshot.Processors, snapshot.MemoryUsed, snapshot.MemoryTotal, snapshot.DiskIsAllIo));
        Assert.Equal(new SystemFigures(), snapshot.System);
        Assert.Equal(0, _system.Open_);
    }

    [Theory]
    [InlineData("WORK", "joe", @"WORK\joe")]
    [InlineData("home", "joe", "joe")]
    [InlineData("", "Everyone", "Everyone")]
    [InlineData(null, null, "S-1-5-18")]
    public void A_user_is_named_once_for_each_sid_and_away_from_the_read(string? domain, string? name, string expected)
    {
        _system.Name = domain is null ? null : (domain, name!);
        _system.Processes[1] = new Fake();
        _system.Processes[2] = new Fake();
        var source = Source();

        Assert.All(Read(source).Processes, info => Assert.Equal("S-1-5-18", info.User));
        Assert.Equal(0, Count("account"));
        Assert.Single(_lookups)();

        Assert.All(Read(source, everything: true).Processes, info => Assert.Equal(expected, info.User));
        Assert.Equal(1, Count("account"));
        Assert.Single(_lookups);
    }

    [Fact]
    public void What_does_not_change_is_read_once()
    {
        _system.Processes[1] = new Fake();
        var source = Source();
        Read(source);
        _system.Processes[1].Command = "other";
        _clock.Seconds = 100;

        Assert.Equal("app.exe -x", Read(source).Processes[0].CommandLine);
        Assert.Equal("app.exe -x", Read(source, everything: true).Processes[0].CommandLine);
        Assert.Equal(1, Count("open 1"));
    }

    [Fact]
    public void A_refusal_is_kept_until_a_read_of_everything()
    {
        _system.Processes[1] = new Fake { Refused = true };
        var source = Source();

        var first = Read(source).Processes[0];
        Assert.Equal((null, null, @"E:\other.exe"), (first.CommandLine, first.User, first.Program));

        _system.Processes[1].Refused = false;
        _clock.Seconds = 100;
        Assert.Null(Read(source).Processes[0].CommandLine);
        Assert.Equal(1, Count("open 1"));

        var again = Read(source, everything: true).Processes[0];
        Assert.Equal(("app.exe -x", "S-1-5-18", @"E:\other.exe"), (again.CommandLine, again.User, again.Program));
        Assert.Equal(1, Count("image 1"));
    }

    [Theory]
    [InlineData(@"\Device\HarddiskVolume2\a.exe", @"E:\a.exe")]
    [InlineData("Registry", null)]
    [InlineData(null, null)]
    public void Without_opening_the_program_comes_from_its_device_path(string? device, string? expected)
    {
        _system.DevicePath = device;
        _system.Processes[1] = new Fake { Refused = true };

        Assert.Equal(expected, Read(Source()).Processes[0].Program);
    }

    [Fact]
    public void A_pid_with_a_new_owner_gives_nothing_to_the_process_of_the_list()
    {
        _system.Processes[1] = new Fake();
        // The process of the list ends before it is opened, and another takes its PID.
        _system.Opening = () => _system.Processes[1].Created = 999;

        var info = Read(Source()).Processes[0];

        Assert.Equal(100, info.Key.Started);
        Assert.Equal((null, null, null), (info.CommandLine, info.User, info.Program));
        Assert.DoesNotContain("command", _system.Calls);
        Assert.Equal(0, Count("image 1"));
        Assert.Equal(0, _system.Open_);
    }

    [Fact]
    public void A_new_process_under_an_old_pid_is_read_anew()
    {
        _system.Processes[1] = new Fake();
        var source = Source();
        Read(source);
        _system.Processes[1] = new Fake { Created = 200, Command = "new" };

        Assert.Equal("new", Read(source).Processes[0].CommandLine);
    }

    [Fact]
    public void Services_and_ports_are_read_every_10_seconds_when_asked_and_for_new_processes()
    {
        _system.Processes[1] = new Fake();
        var source = Source();
        Read(source);
        _system.Port = 81;
        _clock.Seconds = 9;
        Assert.Equal([80, 443], Read(source).Processes[0].Ports);
        Assert.Equal(1, Count("services"));

        _clock.Seconds = 10;
        Assert.Equal([81, 443], Read(source).Processes[0].Ports);
        Read(source, everything: true);
        _system.Processes[2] = new Fake();
        Read(source);
        Read(source);
        Assert.Equal(4, Count("services"));
    }

    [Fact]
    public void A_part_that_fails_is_unknown_and_the_rest_is_there()
    {
        _system.NoServices = _system.NoPorts = true;
        _system.Processes[1] = new Fake();

        var info = Read(Source()).Processes[0];

        Assert.Null(info.Service);
        Assert.Empty(info.Ports);
        Assert.Equal("app.exe -x", info.CommandLine);
    }

    [Fact]
    public void A_cancelled_read_stops_between_processes_and_leaves_no_trace()
    {
        _system.Processes[1] = new Fake();
        _system.Processes[2] = new Fake();
        var source = Source();
        using var cancel = new CancellationTokenSource();
        _system.Opening = cancel.Cancel;

        Assert.ThrowsAny<OperationCanceledException>(() => source.Read(false, cancel.Token));
        Assert.Equal(0, Count("open 2"));
        Assert.Equal(0, _system.Open_);

        _system.Opening = null;
        Read(source);
        Assert.Equal(2, Count("open 1"));
    }

    [Fact]
    public void Details_have_the_folder_and_the_windows_and_no_files()
    {
        _system.Processes[1] = new Fake();

        var details = Source().ReadDetails(new ProcessKey("", 1, 100), default)!;

        Assert.Equal((@"C:\work", null, true), (details.Folder, details.Files, details.FilesUnsupported));
        Assert.Equal(["A window"], details.Windows);
        Assert.Equal(0, _system.Open_);
    }

    [Fact]
    public void Details_without_the_right_to_read_memory_have_no_folder()
    {
        _system.Processes[1] = new Fake();
        _system.RefuseMemory = true;

        var details = Source().ReadDetails(new ProcessKey("", 1, 100), default)!;

        Assert.Null(details.Folder);
        Assert.Equal(["A window"], details.Windows);
        Assert.Equal(["open 1 memory", "open 1"], _system.Calls);
    }

    [Fact]
    public void Details_of_a_process_that_cannot_be_opened_are_empty()
    {
        _system.Processes[1] = new Fake { Refused = true };

        var details = Source().ReadDetails(new ProcessKey("", 1, 100), default)!;

        Assert.Null(details.Folder);
        Assert.Empty(details.Windows);
    }

    [Theory]
    [InlineData("gone")]
    [InlineData("new owner")]
    [InlineData("ended")]
    public void Details_of_a_process_that_ended_are_null(string how)
    {
        _system.Processes[1] = new Fake { Gone = how == "gone", Ended = how == "ended", Created = how == "new owner" ? 101 : 100 };

        Assert.Null(Source().ReadDetails(new ProcessKey("", 1, 100), default));
        Assert.Equal(0, _system.Open_);
    }

    [Fact]
    public void What_another_has_read_is_kept_and_never_replaces_what_is_known()
    {
        _system.Processes[1] = new Fake { Refused = true };
        _system.DevicePath = null;
        _system.Processes[2] = new Fake();
        var source = Source();
        var first = Read(source).Processes;
        Assert.Null(first[0].CommandLine);

        source.Learn([.. first.Select(info => new LearnedProcess(info.Key, "learned.exe -y", @"WORK\ann", @"D:\learned.exe", null))]);
        var learned = Read(source).Processes;

        Assert.Equal(("learned.exe -y", @"WORK\ann", @"D:\learned.exe"), (learned[0].CommandLine, learned[0].User, learned[0].Program));
        Assert.Equal(["learned.exe", "-y"], learned[0].Arguments);
        Assert.Equal(("app.exe -x", "S-1-5-18", @"C:\app.exe"), (learned[1].CommandLine, learned[1].User, learned[1].Program));

        // Still there after a read of everything, and a later answer does not replace it either.
        source.Learn([new LearnedProcess(first[0].Key, "other", "other", "other", null)]);
        Assert.Equal("learned.exe -y", Read(source, everything: true).Processes[0].CommandLine);

        // The PID's next owner has nothing of it.
        _system.Processes[1] = new Fake { Refused = true, Created = 200 };
        Assert.Null(Read(source).Processes[0].CommandLine);
        _system.Processes[1] = new Fake { Refused = true };
        Assert.Null(Read(source).Processes[0].CommandLine);
    }

    private IReadOnlyList<LearnedProcess> Elevated(params ProcessKey[] keys) =>
        ElevatedFormat.ReadProcesses(WindowsElevated.Answer("read", keys, () => throw new InvalidOperationException(), () => _system), keys);

    [Fact]
    public void The_elevated_copy_reads_the_named_processes_each_checked_by_its_start_time()
    {
        _system.Processes[1] = new Fake();
        _system.Processes[2] = new Fake { Created = 101 };
        _system.Processes[3] = new Fake { Refused = true };
        _system.Processes[5] = new Fake { Ended = true };
        ProcessKey[] keys = [new("", 1, 100), new("", 2, 100), new("", 3, 100), new("", 4, 100), new("", 5, 100)];

        var read = Elevated(keys);

        Assert.Equal([
            new LearnedProcess(keys[0], "app.exe -x", @"WORK\joe", @"C:\app.exe", @"C:\work"),
            new LearnedProcess(keys[2], null, null, null, null),
        ], read);
        Assert.Equal(0, _system.Open_);
    }

    [Fact]
    public void The_elevated_copy_reads_all_processes_without_their_folders()
    {
        _system.Processes[1] = new Fake();
        _system.Processes[2] = new Fake { Program = null };
        _system.Name = ("home", "joe");

        var answer = WindowsElevated.Answer("read-all", [], () => throw new InvalidOperationException(), () => _system);
        var read = ElevatedFormat.ReadProcesses(answer, [new("", 1, 100), new("", 2, 100)]);

        Assert.Equal([("joe", @"C:\app.exe", null), ("joe", @"E:\other.exe", null)], read.Select(p => (p.User, p.Program, p.Folder)));
        Assert.DoesNotContain(_system.Calls, call => call.EndsWith("memory", StringComparison.Ordinal));
        // One lookup for the SID they share.
        Assert.Equal(1, Count("account"));
        Assert.Equal(0, _system.Open_);
    }
}
