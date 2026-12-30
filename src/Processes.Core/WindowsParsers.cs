using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Processes.Core;

/// <summary>What the system filled: the bytes, how many of them, and the address they had, as pointers in them count from it.</summary>
internal readonly record struct WindowsBuffer(byte[] Bytes, int Length, ulong Address)
{
    public ReadOnlySpan<byte> Span => Bytes.AsSpan(0, Math.Clamp(Length, 0, Bytes.Length));
}

/// <summary>What is used of a SYSTEM_PROCESS_INFORMATION. The times are FILETIME units of 100 ns.</summary>
internal readonly record struct WindowsProcessRow
{
    public required int Pid { get; init; }
    public required int ParentPid { get; init; }
    public required string Name { get; init; }
    public required long Created { get; init; }
    public long UserTime { get; init; }
    public long KernelTime { get; init; }
    public int Threads { get; init; }
    public int Priority { get; init; }
    public int Handles { get; init; }
    public int Session { get; init; }
    public long PrivateWorkingSet { get; init; }
    public long Virtual { get; init; }
    public long PageFaults { get; init; }
    public long PeakWorkingSet { get; init; }
    public long WorkingSet { get; init; }
    public long PagedPool { get; init; }
    public long NonpagedPool { get; init; }
    public long PeakCommit { get; init; }
    public long Commit { get; init; }
    public long Read { get; init; }
    public long Written { get; init; }
}

/// <summary>
/// Parses what Windows fills into buffers. All of it is pure, and nothing outside a buffer is ever read, whatever its offsets and
/// lengths say.
/// </summary>
internal static class WindowsParsers
{
    // SYSTEM_PROCESS_INFORMATION of 64-bit Windows: the offsets of what is read. The threads follow it.
    private static class Process
    {
        public const int NextEntryOffset = 0x00, NumberOfThreads = 0x04, WorkingSetPrivateSize = 0x08, CreateTime = 0x20,
            UserTime = 0x28, KernelTime = 0x30, ImageName = 0x38, BasePriority = 0x48, UniqueProcessId = 0x50,
            InheritedFromUniqueProcessId = 0x58, HandleCount = 0x60, SessionId = 0x64, VirtualSize = 0x78,
            PageFaultCount = 0x80, PeakWorkingSetSize = 0x88, WorkingSetSize = 0x90, QuotaPagedPoolUsage = 0xA0,
            QuotaNonPagedPoolUsage = 0xB0, PeakPagefileUsage = 0xC0, PrivatePageCount = 0xC8, ReadTransferCount = 0xE8,
            WriteTransferCount = 0xF0, Size = 0x100;
    }

    private const int TcpRowSize = 24, Tcp6RowSize = 56, ServiceSize = 56, PageFileSize = 32;
    private const int PerformanceSize = 104, MemoryStatusSize = 64;

    /// <summary>The processes of SystemProcessInformation, without the idle process.</summary>
    /// <exception cref="InvalidDataException">An entry does not lie in the buffer.</exception>
    public static List<WindowsProcessRow> Processes(WindowsBuffer buffer)
    {
        var all = buffer.Span;
        var rows = new List<WindowsProcessRow>();
        int at = 0;
        while (true)
        {
            if (at > all.Length - Process.Size)
                throw new InvalidDataException("The list of processes ends in the middle of an entry.");

            var entry = all[at..];
            int pid = (int)Long(entry, Process.UniqueProcessId);
            if (pid != 0)
            {
                rows.Add(new WindowsProcessRow
                {
                    Pid = pid,
                    ParentPid = (int)Long(entry, Process.InheritedFromUniqueProcessId),
                    Name = UnicodeString(all, buffer.Address, entry[Process.ImageName..]),
                    Created = Long(entry, Process.CreateTime),
                    UserTime = Math.Max(0, Long(entry, Process.UserTime)),
                    KernelTime = Math.Max(0, Long(entry, Process.KernelTime)),
                    Threads = Int(entry, Process.NumberOfThreads),
                    Priority = Int(entry, Process.BasePriority),
                    Handles = Int(entry, Process.HandleCount),
                    Session = Int(entry, Process.SessionId),
                    PrivateWorkingSet = Long(entry, Process.WorkingSetPrivateSize),
                    Virtual = Long(entry, Process.VirtualSize),
                    PageFaults = UInt(entry, Process.PageFaultCount),
                    PeakWorkingSet = Long(entry, Process.PeakWorkingSetSize),
                    WorkingSet = Long(entry, Process.WorkingSetSize),
                    PagedPool = Long(entry, Process.QuotaPagedPoolUsage),
                    NonpagedPool = Long(entry, Process.QuotaNonPagedPoolUsage),
                    PeakCommit = Long(entry, Process.PeakPagefileUsage),
                    Commit = Long(entry, Process.PrivatePageCount),
                    Read = Long(entry, Process.ReadTransferCount),
                    Written = Long(entry, Process.WriteTransferCount),
                });
            }

            uint next = UInt(entry, Process.NextEntryOffset);
            if (next == 0)
                return rows;
            // At least one entry forward, so the list cannot go on without end.
            if (next < Process.Size || next > (uint)(all.Length - at))
                throw new InvalidDataException("The list of processes points outside itself.");
            at += (int)next;
        }
    }

    /// <summary>The page files of SystemPageFileInformation. With none the system fills nothing.</summary>
    public static List<PageFile> PageFiles(WindowsBuffer buffer, long pageSize)
    {
        var all = buffer.Span;
        var files = new List<PageFile>();
        if (all.IsEmpty)
            return files;

        int at = 0;
        while (true)
        {
            if (at > all.Length - PageFileSize)
                throw new InvalidDataException("The list of page files ends in the middle of an entry.");

            var entry = all[at..];
            string path = UnicodeString(all, buffer.Address, entry[16..]);
            if (path.StartsWith(@"\??\", StringComparison.Ordinal))
                path = path[4..];
            files.Add(new PageFile(path, UInt(entry, 4) * pageSize, UInt(entry, 8) * pageSize, UInt(entry, 12) * pageSize));

            uint next = UInt(entry, 0);
            if (next == 0)
                return files;
            if (next < PageFileSize || next > (uint)(all.Length - at))
                throw new InvalidDataException("The list of page files points outside itself.");
            at += (int)next;
        }
    }

    /// <summary>Adds the ports of a MIB_TCPTABLE_OWNER_PID, or its v6 form, to those of their processes.</summary>
    public static void Listeners(ReadOnlySpan<byte> table, bool v6, Dictionary<int, SortedSet<int>> ports)
    {
        if (table.Length < 4)
            return;

        int size = v6 ? Tcp6RowSize : TcpRowSize;
        uint count = Math.Min(UInt(table, 0), (uint)((table.Length - 4) / size));
        for (int i = 0; i < count; i++)
        {
            var row = table.Slice(4 + i * size, size);
            int port = BinaryPrimitives.ReadUInt16BigEndian(row[(v6 ? 20 : 8)..]);
            int pid = Int(row, v6 ? 52 : 20);
            if (!ports.TryGetValue(pid, out var own))
                ports[pid] = own = [];
            own.Add(port);
        }
    }

    /// <summary>Adds the PID and name of each ENUM_SERVICE_STATUS_PROCESS that has a process.</summary>
    public static void Services(WindowsBuffer buffer, int count, List<(int Pid, string Name)> services)
    {
        var all = buffer.Span;
        for (int i = 0; i < count && i <= (all.Length / ServiceSize) - 1; i++)
        {
            var entry = all.Slice(i * ServiceSize, ServiceSize);
            int pid = Int(entry, 44);
            ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(entry);
            if (pid != 0 && ZeroEnded(all, buffer.Address, pointer) is { Length: > 0 } name)
                services.Add((pid, name));
        }
    }

    /// <summary>The figures of a PERFORMANCE_INFORMATION, or null when it is too short.</summary>
    public static SystemFigures? Performance(ReadOnlySpan<byte> info)
    {
        if (info.Length < PerformanceSize)
            return null;

        long page = Long(info, 80);
        long Bytes(ReadOnlySpan<byte> all, int at) => Long(all, at) * page;
        return new SystemFigures
        {
            CommitUsed = Bytes(info, 8),
            CommitLimit = Bytes(info, 16),
            CommitPeak = Bytes(info, 24),
            Cache = Bytes(info, 48),
            KernelPaged = Bytes(info, 64),
            KernelNonpaged = Bytes(info, 72),
            Handles = Int(info, 88),
            Threads = Int(info, 96),
        };
    }

    /// <summary>The physical memory in use and in total of a MEMORYSTATUSEX, or zeros when it is too short.</summary>
    public static (long Used, long Total) Memory(ReadOnlySpan<byte> status)
    {
        if (status.Length < MemoryStatusSize)
            return default;

        long total = Long(status, 8);
        return (Math.Max(0, total - Long(status, 16)), total);
    }

    /// <summary>
    /// The path with its drive instead of its device, as in <c>\Device\HarddiskVolume3\x</c>, by the longest device that is a whole
    /// part of its start. A path of no known device is given back as it is.
    /// </summary>
    /// <param name="drives">The device of each drive, as <c>C:</c> and <c>\Device\HarddiskVolume3</c>.</param>
    public static string DrivePath(string path, IReadOnlyList<(string Drive, string Device)> drives)
    {
        const string network = @"\Device\Mup\";
        if (path.StartsWith(network, StringComparison.OrdinalIgnoreCase))
            return @"\\" + path[network.Length..];

        (string Drive, string Device)? best = null;
        foreach (var (drive, device) in drives)
        {
            if (device.Length > 0 && path.Length > device.Length && path[device.Length] == '\\'
                && path.StartsWith(device, StringComparison.OrdinalIgnoreCase) && device.Length > (best?.Device.Length ?? 0))
                best = (drive, device);
        }

        return best is { } found ? found.Drive + path[found.Device.Length..] : path;
    }

    /// <summary>The text form of a SID, "S-1-5-18", or null when the bytes are not one.</summary>
    public static string? Sid(ReadOnlySpan<byte> sid)
    {
        if (sid.Length < 8 || sid[1] > 15 || sid.Length < 8 + sid[1] * 4)
            return null;

        ulong authority = 0;
        for (int i = 2; i < 8; i++)
            authority = authority << 8 | sid[i];
        var text = new StringBuilder("S-").Append(sid[0].ToString(CultureInfo.InvariantCulture)).Append('-').Append(authority.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i < sid[1]; i++)
            text.Append('-').Append(UInt(sid, 8 + i * 4).ToString(CultureInfo.InvariantCulture));
        return text.ToString();
    }

    /// <summary>
    /// The parts of a command line as CommandLineToArgvW splits it, or null when it is empty. The program's name ends at its closing
    /// quote or at a space, and backslashes mean nothing in it. After it, 2n backslashes before a quote are n and the quote opens or
    /// closes, 2n+1 are n and the quote is text, and each third quote of a row, counting the one that opened, is text.
    /// </summary>
    public static IReadOnlyList<string>? Arguments(string commandLine)
    {
        if (commandLine.Length == 0)
            return null;

        var result = new List<string>();
        var current = new StringBuilder();
        int i = 0;
        if (commandLine[0] == '"')
        {
            int end = commandLine.IndexOf('"', 1);
            result.Add(end < 0 ? commandLine[1..] : commandLine[1..end]);
            i = end < 0 ? commandLine.Length : end + 1;
        }
        else
        {
            while (i < commandLine.Length && commandLine[i] is not (' ' or '\t'))
                i++;
            result.Add(commandLine[..i]);
        }

        while (i < commandLine.Length && commandLine[i] is ' ' or '\t')
            i++;

        bool pending = i < commandLine.Length;
        int quotes = 0, backslashes = 0;
        while (i < commandLine.Length)
        {
            char c = commandLine[i];
            if (c is ' ' or '\t' && quotes == 0)
            {
                result.Add(current.ToString());
                current.Clear();
                while (i < commandLine.Length && commandLine[i] is ' ' or '\t')
                    i++;
                pending = i < commandLine.Length;
                backslashes = 0;
            }
            else if (c == '\\')
            {
                current.Append(c);
                backslashes++;
                i++;
            }
            else if (c == '"')
            {
                if (backslashes % 2 == 0)
                {
                    current.Length -= backslashes / 2;
                    quotes++;
                }
                else
                {
                    current.Length -= backslashes / 2 + 1;
                    current.Append('"');
                }

                backslashes = 0;
                for (i++; ; i++)
                {
                    if (quotes == 3)
                    {
                        current.Append('"');
                        quotes = 1;
                    }

                    if (i >= commandLine.Length || commandLine[i] != '"')
                        break;
                    quotes++;
                }

                if (quotes == 2)
                    quotes = 0;
            }
            else
            {
                current.Append(c);
                backslashes = 0;
                i++;
            }
        }

        if (pending)
            result.Add(current.ToString());
        return result;
    }

    /// <summary>Reads the memory of another process, or returns false.</summary>
    internal delegate bool ReadMemory(ulong address, Span<byte> into);

    /// <summary>
    /// The working folder of a 64-bit process, from PEB.ProcessParameters (0x20) and its CurrentDirectory.DosPath (0x38), or null.
    /// </summary>
    public static string? WorkingFolder(ulong peb, ReadMemory read)
    {
        Span<byte> pointer = stackalloc byte[8];
        Span<byte> text = stackalloc byte[16];
        if (peb == 0 || !read(peb + 0x20, pointer))
            return null;

        ulong parameters = BinaryPrimitives.ReadUInt64LittleEndian(pointer);
        if (parameters == 0 || !read(parameters + 0x38, text))
            return null;

        int length = BinaryPrimitives.ReadUInt16LittleEndian(text);
        ulong address = BinaryPrimitives.ReadUInt64LittleEndian(text[8..]);
        if (length == 0 || length % 2 != 0 || address == 0)
            return null;

        var bytes = new byte[length];
        if (!read(address, bytes))
            return null;

        string folder = Encoding.Unicode.GetString(bytes);
        // Windows keeps a backslash at the end, which belongs there for a drive only.
        return folder.Length > 3 && folder.EndsWith('\\') ? folder[..^1] : folder;
    }

    // The text of a UNICODE_STRING whose characters lie in the same buffer, or empty.
    private static string UnicodeString(ReadOnlySpan<byte> all, ulong address, ReadOnlySpan<byte> header)
    {
        int length = BinaryPrimitives.ReadUInt16LittleEndian(header) & ~1;
        ulong pointer = BinaryPrimitives.ReadUInt64LittleEndian(header[8..]);
        if (length == 0 || pointer < address || pointer - address > (ulong)all.Length || (ulong)length > (ulong)all.Length - (pointer - address))
            return "";

        return Encoding.Unicode.GetString(all.Slice((int)(pointer - address), length));
    }

    private static string? ZeroEnded(ReadOnlySpan<byte> all, ulong address, ulong pointer)
    {
        if (pointer < address || pointer - address >= (ulong)all.Length)
            return null;

        var rest = all[(int)(pointer - address)..];
        for (int i = 0; i + 1 < rest.Length; i += 2)
        {
            if (rest[i] == 0 && rest[i + 1] == 0)
                return Encoding.Unicode.GetString(rest[..i]);
        }

        return null;
    }

    private static long Long(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt64LittleEndian(bytes[at..]);

    private static int Int(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);

    private static uint UInt(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[at..]);
}
