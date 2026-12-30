using System.Text;
using static Processes.Core.Tests.WindowsBuffers;

namespace Processes.Core.Tests;

public sealed class WindowsParsersTests
{
    [Fact]
    public void Every_field_of_a_process_is_read_from_its_offset()
    {
        var bytes = ProcessEntries((0, 0, 0, null), (42, 4, 1234, "app.exe"));
        int at = 256 + 8;
        Put(bytes, at + 0x04, 7);
        Put(bytes, at + 0x48, 8);
        Put(bytes, at + 0x60, 9);
        Put(bytes, at + 0x64, 2);
        Put(bytes, at + 0x80, -1);
        foreach (var (offset, value) in ((int, long)[])[(0x08, 100), (0x28, 101), (0x30, 102), (0x78, 103), (0x88, 104), (0x90, 105),
            (0xA0, 106), (0xB0, 107), (0xC0, 108), (0xC8, 109), (0xE8, 110), (0xF0, 111)])
            Put(bytes, at + offset, value);

        var row = Assert.Single(WindowsParsers.Processes(Buffer(bytes)));

        Assert.Equal(new WindowsProcessRow
        {
            Pid = 42, ParentPid = 4, Name = "app.exe", Created = 1234, Threads = 7, Priority = 8, Handles = 9, Session = 2,
            PageFaults = uint.MaxValue, PrivateWorkingSet = 100, UserTime = 101, KernelTime = 102, Virtual = 103, PeakWorkingSet = 104,
            WorkingSet = 105, PagedPool = 106, NonpagedPool = 107, PeakCommit = 108, Commit = 109, Read = 110, Written = 111,
        }, row);
    }

    [Fact]
    public void The_idle_process_is_left_out_and_the_others_are_kept_in_order()
    {
        var bytes = ProcessEntries((0, 0, 0, null), (4, 0, 1, "System"), (100, 4, 2, "Registry"), (200, 4, 3, "Memory Compression"));

        Assert.Equal(["System", "Registry", "Memory Compression"], WindowsParsers.Processes(Buffer(bytes)).Select(row => row.Name));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(255)]
    public void A_list_that_is_cut_short_is_an_error(int length) =>
        Assert.Throws<InvalidDataException>(() => WindowsParsers.Processes(Buffer(ProcessEntries((1, 0, 1, "a")), length)));

    [Fact]
    public void A_list_cut_in_its_second_entry_is_an_error()
    {
        var bytes = ProcessEntries((1, 0, 1, "a"), (2, 0, 1, "b"));

        Assert.Throws<InvalidDataException>(() => WindowsParsers.Processes(Buffer(bytes, bytes.Length - 100)));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(255)]
    [InlineData(1 << 20)]
    [InlineData(-1)]
    public void A_next_offset_that_does_not_lead_to_an_entry_is_an_error(int next)
    {
        var bytes = ProcessEntries((1, 0, 1, "a"), (2, 0, 1, "b"));
        Put(bytes, 0, next);

        Assert.Throws<InvalidDataException>(() => WindowsParsers.Processes(Buffer(bytes)));
    }

    [Fact]
    public void A_next_offset_of_zero_ends_the_list()
    {
        var bytes = ProcessEntries((1, 0, 1, "a"), (2, 0, 1, "b"));
        Put(bytes, 0, 0);

        Assert.Equal(1, Assert.Single(WindowsParsers.Processes(Buffer(bytes))).Pid);
    }

    [Theory]
    [InlineData((long)Address - 2, 4)]
    [InlineData((long)Address + (1 << 20), 4)]
    [InlineData((long)Address + 256, 60000)]
    [InlineData(-8, 4)]
    public void A_name_outside_the_buffer_is_not_read(long pointer, int length)
    {
        var bytes = ProcessEntries((1, 0, 1, "name"));
        Put(bytes, 0x38, (ushort)length);
        Put(bytes, 0x40, pointer);

        Assert.Equal("", Assert.Single(WindowsParsers.Processes(Buffer(bytes))).Name);
    }

    [Fact]
    public void A_name_of_odd_length_loses_its_half_character()
    {
        var bytes = ProcessEntries((1, 0, 1, "name"));
        Put(bytes, 0x38, (ushort)5);

        Assert.Equal("na", Assert.Single(WindowsParsers.Processes(Buffer(bytes))).Name);
    }

    [Fact]
    public void Page_files_are_read_with_their_paths_and_sizes_in_bytes()
    {
        var first = Encoding.Unicode.GetBytes(@"\??\C:\pagefile.sys");
        var second = Encoding.Unicode.GetBytes(@"D:\pagefile.sys");
        var bytes = new byte[256];
        Put(bytes, 0, 100);
        Put(bytes, 4, 10);
        Put(bytes, 8, 2);
        Put(bytes, 12, 5);
        Put(bytes, 16, (ushort)first.Length);
        Put(bytes, 24, (long)(Address + 32));
        first.CopyTo(bytes, 32);
        Put(bytes, 100 + 4, -1);
        Put(bytes, 100 + 16, (ushort)second.Length);
        Put(bytes, 100 + 24, (long)(Address + 132));
        second.CopyTo(bytes, 132);

        var files = WindowsParsers.PageFiles(Buffer(bytes), 4096);

        Assert.Equal([new PageFile(@"C:\pagefile.sys", 40960, 8192, 20480), new PageFile(@"D:\pagefile.sys", uint.MaxValue * 4096L, 0, 0)], files);
        Assert.Empty(WindowsParsers.PageFiles(Buffer(bytes, 0), 4096));
        Assert.Throws<InvalidDataException>(() => WindowsParsers.PageFiles(Buffer(bytes, 20), 4096));
        Assert.Throws<InvalidDataException>(() => WindowsParsers.PageFiles(Buffer(bytes, 120), 4096));
        Put(bytes, 0, 8);
        Assert.Throws<InvalidDataException>(() => WindowsParsers.PageFiles(Buffer(bytes), 4096));
        Put(bytes, 0, 10000);
        Assert.Throws<InvalidDataException>(() => WindowsParsers.PageFiles(Buffer(bytes), 4096));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Listening_ports_are_in_network_byte_order_and_belong_to_their_process(bool v6)
    {
        var table = Listeners(v6, (8080, 5), (443, 5), (8080, 5), (22, 9));
        var ports = new Dictionary<int, SortedSet<int>>();

        WindowsParsers.Listeners(table, v6, ports);

        Assert.Equal([443, 8080], ports[5]);
        Assert.Equal([22], ports[9]);
    }

    [Theory]
    [InlineData(false, 24)]
    [InlineData(true, 56)]
    public void A_table_that_says_more_than_it_holds_gives_what_it_holds(bool v6, int size)
    {
        var table = Listeners(v6, (80, 1), (81, 2));
        Put(table, 0, -1);
        var ports = new Dictionary<int, SortedSet<int>>();

        WindowsParsers.Listeners(table.AsSpan(0, 4 + size + 3), v6, ports);
        WindowsParsers.Listeners(table.AsSpan(0, 3), v6, ports);
        WindowsParsers.Listeners([], v6, ports);

        Assert.Equal([1], ports.Keys);
    }

    [Fact]
    public void Services_with_a_process_are_listed_and_bad_names_and_counts_are_passed_over()
    {
        var (bytes, count) = Services((7, "Dnscache"), (0, "Stopped"), (7, "NlaSvc"), (8, "Bad"));
        Put(bytes, 3 * 56, (long)(Address + 100000));
        var found = new List<(int, string)>();

        WindowsParsers.Services(Buffer(bytes), count + 1000, found);

        Assert.Equal([(7, "Dnscache"), (7, "NlaSvc")], found);
        found.Clear();
        // The name of the first is cut before its end, and the other entries are not all there.
        WindowsParsers.Services(Buffer(bytes, 4 * 56 + 4), count, found);
        WindowsParsers.Services(Buffer(bytes, 55), count, found);
        Assert.Empty(found);
    }

    [Fact]
    public void Performance_figures_are_in_pages_and_counts()
    {
        var info = new byte[104];
        Put(info, 80, 4096L);
        foreach (var (at, value) in ((int, long)[])[(8, 1), (16, 2), (24, 3), (48, 4), (64, 5), (72, 6)])
            Put(info, at, value);
        Put(info, 88, 7);
        Put(info, 96, 8);

        Assert.Equal(new SystemFigures
        {
            CommitUsed = 4096, CommitLimit = 8192, CommitPeak = 12288, Cache = 16384, KernelPaged = 20480, KernelNonpaged = 24576,
            Handles = 7, Threads = 8,
        }, WindowsParsers.Performance(info));
        Assert.Null(WindowsParsers.Performance(info.AsSpan(0, 103)));
    }

    [Fact]
    public void Memory_in_use_is_what_is_not_available()
    {
        var status = new byte[64];
        Put(status, 8, 1000L);
        Put(status, 16, 300L);

        Assert.Equal((700, 1000), WindowsParsers.Memory(status));
        Assert.Equal((0, 0), WindowsParsers.Memory(status.AsSpan(0, 63)));
    }

    [Theory]
    [InlineData(@"\Device\HarddiskVolume1\a\b.exe", @"C:\a\b.exe")]
    [InlineData(@"\Device\HarddiskVolume10\b.exe", @"D:\b.exe")]
    [InlineData(@"\device\harddiskvolume1\b.exe", @"C:\b.exe")]
    [InlineData(@"\Device\HarddiskVolume1\mounted\b.exe", @"M:\b.exe")]
    [InlineData(@"\Device\HarddiskVolume100\b.exe", @"\Device\HarddiskVolume100\b.exe")]
    [InlineData(@"\Device\HarddiskVolume1", @"\Device\HarddiskVolume1")]
    [InlineData(@"\Device\Mup\server\share\b.exe", @"\\server\share\b.exe")]
    public void A_device_path_gets_its_drive_by_the_longest_whole_device(string path, string expected)
    {
        (string, string)[] drives = [("C:", @"\Device\HarddiskVolume1"), ("D:", @"\Device\HarddiskVolume10"),
            ("M:", @"\Device\HarddiskVolume1\mounted"), ("Z:", "")];

        Assert.Equal(expected, WindowsParsers.DrivePath(path, drives));
    }

    [Fact]
    public void A_sid_is_written_as_text_and_a_cut_one_is_refused()
    {
        byte[] sid = [1, 2, 0, 0, 0, 0, 0, 5, 32, 0, 0, 0, 32, 2, 0, 0];

        Assert.Equal("S-1-5-32-544", WindowsParsers.Sid(sid));
        Assert.Null(WindowsParsers.Sid(sid.AsSpan(0, 15)));
        Assert.Null(WindowsParsers.Sid(sid.AsSpan(0, 7)));
        Assert.Null(WindowsParsers.Sid([1, 16, .. new byte[70]]));
    }

    // The arguments are written with | between them.
    [Theory]
    [InlineData("app", "app")]
    [InlineData("app a  b\tc ", "app|a|b|c")]
    [InlineData(@"""C:\Program Files\a.exe"" x", @"C:\Program Files\a.exe|x")]
    [InlineData(@"""a\"" b", @"a\|b")]
    [InlineData(@"""ab""cd ef", "ab|cd|ef")]
    [InlineData(@"a""b c""d e", @"a""b|c""d|e", "program")]
    [InlineData(@"""open", "open")]
    [InlineData(" a b", "|a|b")]
    [InlineData(@"p ""a b"" c", "p|a b|c")]
    [InlineData(@"p """"", "p|")]
    [InlineData(@"p """" x", "p||x")]
    [InlineData(@"p a\\b d""e f""g", @"p|a\\b|de fg")]
    [InlineData(@"p a\""b c", @"p|a""b|c")]
    [InlineData(@"p a\\""b c""", @"p|a\b c")]
    [InlineData(@"p a\\\""b c", @"p|a\""b|c")]
    [InlineData(@"p ""a\\"" b", @"p|a\|b")]
    [InlineData(@"p """"""""", @"p|""")]
    [InlineData(@"p ""abc""""def"" ghi"" xxx", @"p|abc""def|ghi xxx")]
    [InlineData(@"p ""abc""""""def"" ghi"" xxx", @"p|abc""def ghi|xxx")]
    [InlineData(@"p abc""""""def"" ghi"" xxx", @"p|abc""def|ghi xxx")]
    [InlineData(@"p abc""""""""def"" ghi"" xxx", @"p|abc""def ghi|xxx")]
    [InlineData(@"p ""unclosed a ", "p|unclosed a ")]
    public void A_command_line_is_split_as_windows_splits_it(string line, string expected, string? kind = null)
    {
        // The program's name is cut at the space, quotes or not, when it does not start with one.
        if (kind == "program")
            expected = @"a""b|cd e";
        Assert.Equal(expected.Split('|'), WindowsParsers.Arguments(line));
    }

    [Fact]
    public void An_empty_command_line_has_no_arguments() => Assert.Null(WindowsParsers.Arguments(""));

    [Theory]
    [InlineData("good", @"C:\work")]
    [InlineData("drive", @"C:\")]
    [InlineData("no peb", null)]
    [InlineData("no parameters", null)]
    [InlineData("parameters refused", null)]
    [InlineData("string refused", null)]
    [InlineData("text refused", null)]
    [InlineData("odd", null)]
    [InlineData("empty", null)]
    [InlineData("no text", null)]
    public void The_working_folder_is_read_step_by_step_from_the_memory(string what, string? expected)
    {
        var text = Encoding.Unicode.GetBytes(what == "drive" ? @"C:\" : @"C:\work\");
        var pointer = new byte[8];
        var header = new byte[16];
        Put(pointer, 0, what == "no parameters" ? 0L : 0x2000);
        Put(header, 0, (ushort)(what == "odd" ? 3 : what == "empty" ? 0 : text.Length));
        Put(header, 8, what == "no text" ? 0L : 0x3000);
        var memory = new Dictionary<ulong, byte[]> { [0x1020] = pointer, [0x2038] = header, [0x3000] = text };
        ulong? missing = what switch { "parameters refused" => 0x1020, "string refused" => 0x2038, "text refused" => 0x3000, _ => null };

        string? folder = WindowsParsers.WorkingFolder(what == "no peb" ? 0UL : 0x1000, (address, into) =>
        {
            if (address == missing || !memory.TryGetValue(address, out var found) || found.Length < into.Length)
                return false;
            found.AsSpan(0, into.Length).CopyTo(into);
            return true;
        });

        Assert.Equal(expected, folder);
    }
}
