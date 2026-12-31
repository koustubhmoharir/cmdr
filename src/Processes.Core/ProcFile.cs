using System.Buffers.Text;
using System.Text;

namespace Processes.Core;

/// <summary>Parses the files of /proc. All of it is pure: bytes in, a value out, and no input makes it throw.</summary>
internal static class ProcFile
{
    /// <summary>The most characters of a command line that are kept.</summary>
    internal const int MaxCommandLine = 32768;

    /// <summary>What is used of /proc/PID/stat. The times are in clock ticks.</summary>
    internal readonly record struct Stat(string Name, char State, int ParentPid, long Flags, long CpuTicks, int Threads, long StartTicks)
    {
        public long UserTicks { get; init; }
        public long SystemTicks { get; init; }
        public int Session { get; init; }
        public int Nice { get; init; }

        /// <summary>The page faults, those that needed the disk and those that did not.</summary>
        public long Faults { get; init; }
    }

    /// <summary>
    /// Parses /proc/PID/stat, or returns null when it is not one. The name is between the first '(' and the last ')', as it can
    /// hold parentheses, spaces and line breaks itself.
    /// </summary>
    internal static Stat? ParseStat(ReadOnlySpan<byte> text)
    {
        int open = text.IndexOf((byte)'(');
        int close = text.LastIndexOf((byte)')');
        if (open < 0 || close < open)
            return null;

        var rest = text[(close + 1)..];
        char state = ' ';
        long parent = 0, session = 0, flags = 0, minor = 0, major = 0, user = 0, system = 0, nice = 0, threads = 0, start = 0;

        // The state is field 3, and the last one needed is the start time, field 22.
        for (int field = 3; field <= 22; field++)
        {
            var token = NextToken(ref rest);
            if (token.IsEmpty)
                return null;

            bool valid = field switch
            {
                4 => TryNumber(token, out parent),
                6 => TryNumber(token, out session),
                9 => TryNumber(token, out flags),
                10 => TryNumber(token, out minor),
                12 => TryNumber(token, out major),
                14 => TryNumber(token, out user),
                15 => TryNumber(token, out system),
                19 => TryNumber(token, out nice),
                20 => TryNumber(token, out threads),
                22 => TryNumber(token, out start),
                _ => true,
            };
            if (!valid)
                return null;
            if (field == 3)
                state = (char)token[0];
        }

        string name = Encoding.UTF8.GetString(text[(open + 1)..close]);
        return new Stat(name, state, (int)parent, flags, user + system, (int)threads, start)
        {
            UserTicks = user,
            SystemTicks = system,
            Session = (int)session,
            Nice = (int)nice,
            Faults = minor + major,
        };
    }

    /// <summary>The bytes of resident memory that is not shared, from /proc/PID/statm, never below 0.</summary>
    internal static long ParseStatm(ReadOnlySpan<byte> text, long pageSize)
    {
        NextToken(ref text);
        if (!TryNumber(NextToken(ref text), out long resident) || !TryNumber(NextToken(ref text), out long shared))
            return 0;

        return Math.Max(0, resident - shared) * pageSize;
    }

    /// <summary>The bytes of address space and of resident memory, from /proc/PID/statm, or null.</summary>
    internal static (long Virtual, long Resident)? ParseSizes(ReadOnlySpan<byte> text, long pageSize) =>
        TryNumber(NextToken(ref text), out long size) && TryNumber(NextToken(ref text), out long resident)
            ? (size * pageSize, resident * pageSize)
            : null;

    /// <summary>
    /// The swap and the largest resident memory of /proc/PID/status. A process with memory of its own and no swap line has none in
    /// swap.
    /// </summary>
    internal static (long? Swap, long? PeakResident) ParseStatusMemory(ReadOnlySpan<byte> text) =>
        (FindMemory(text, "VmSwap:"u8) ?? (FindMemory(text, "VmRSS:"u8) is null ? null : 0), FindMemory(text, "VmHWM:"u8));

    /// <summary>
    /// The arguments in /proc/PID/cmdline, or null when there are none. Trailing NULs are dropped, and at most
    /// <see cref="MaxCommandLine"/> characters are kept in total.
    /// </summary>
    internal static IReadOnlyList<string>? ParseCmdline(ReadOnlySpan<byte> text)
    {
        text = text.TrimEnd((byte)0);
        if (text.IsEmpty)
            return null;

        var arguments = new List<string>();
        int left = MaxCommandLine;
        while (left > 0)
        {
            int end = text.IndexOf((byte)0);
            var part = end < 0 ? text : text[..end];

            // A character takes at most 4 bytes, so this is enough to fill what is left.
            string argument = Encoding.UTF8.GetString(part[..Math.Min(part.Length, (left + 1) * 4)]);
            if (argument.Length > left)
                argument = argument[..(char.IsHighSurrogate(argument[left - 1]) ? left - 1 : left)];

            arguments.Add(argument);
            left -= argument.Length;
            if (end < 0)
                break;
            text = text[(end + 1)..];
        }

        return arguments;
    }

    /// <summary>The effective user id, the second number of the "Uid:" line of /proc/PID/status.</summary>
    internal static uint? ParseUid(ReadOnlySpan<byte> text)
    {
        var line = FindLine(text, "Uid:"u8);
        NextToken(ref line);
        return TryNumber(NextToken(ref line), out long uid) && uid is >= 0 and <= uint.MaxValue ? (uint)uid : null;
    }

    /// <summary>The names of the users of /etc/passwd by uid. The first of a uid counts, as for the system.</summary>
    internal static Dictionary<uint, string> ParsePasswd(ReadOnlySpan<byte> text)
    {
        var users = new Dictionary<uint, string>();
        while (!text.IsEmpty)
        {
            // name:password:uid:...
            var line = NextLine(ref text);
            int name = line.IndexOf((byte)':');
            if (name <= 0 || line[0] is (byte)'#' or (byte)'+' or (byte)'-')
                continue;
            var rest = line[(name + 1)..];
            int password = rest.IndexOf((byte)':');
            if (password < 0)
                continue;
            rest = rest[(password + 1)..];
            int end = rest.IndexOf((byte)':');
            if (end > 0 && TryNumber(rest[..end], out long uid) && uid is >= 0 and <= uint.MaxValue)
                users.TryAdd((uint)uid, Encoding.UTF8.GetString(line[..name]));
        }

        return users;
    }

    /// <summary>
    /// Whether the process ignores the first signal and not the second, from the "SigIgn:" mask of /proc/PID/status.
    /// </summary>
    internal static bool IgnoresOnly(ReadOnlySpan<byte> text, int ignored, int heard)
    {
        var line = FindLine(text, "SigIgn:"u8);
        var token = NextToken(ref line);
        return Utf8Parser.TryParse(token, out ulong mask, out int used, 'x') && used == token.Length
            && (mask & (1UL << (ignored - 1))) != 0 && (mask & (1UL << (heard - 1))) == 0;
    }

    /// <summary>The bytes read and written, from /proc/PID/io, or null when either line is missing.</summary>
    internal static (long Read, long Written)? ParseIo(ReadOnlySpan<byte> text)
    {
        var read = FindLine(text, "read_bytes:"u8);
        var written = FindLine(text, "write_bytes:"u8);
        return TryNumber(NextToken(ref read), out long r) && TryNumber(NextToken(ref written), out long w) ? (r, w) : null;
    }

    /// <summary>A value of /proc/meminfo in bytes, or 0. The name includes the colon.</summary>
    internal static long ParseMemory(ReadOnlySpan<byte> text, ReadOnlySpan<byte> name) => FindMemory(text, name) ?? 0;

    /// <summary>A value in kilobytes of a line "name value kB", in bytes, or null when the line is not there.</summary>
    internal static long? FindMemory(ReadOnlySpan<byte> text, ReadOnlySpan<byte> name)
    {
        var line = FindLine(text, name);
        return TryNumber(NextToken(ref line), out long kilobytes) ? kilobytes * 1024 : null;
    }

    /// <summary>How often the kernel ended a process for want of memory, from /proc/vmstat, or null.</summary>
    internal static long? ParseOutOfMemoryEnds(ReadOnlySpan<byte> text)
    {
        var line = FindLine(text, "oom_kill "u8);
        return TryNumber(NextToken(ref line), out long count) ? count : null;
    }

    /// <summary>
    /// Whether the commit limit is enforced, from /proc/sys/vm/overcommit_memory, or null when it is not there. Only mode 2 enforces it.
    /// </summary>
    internal static bool? ParseCommitEnforced(ReadOnlySpan<byte> text)
    {
        var line = text;
        return TryNumber(NextToken(ref line), out long mode) ? mode == 2 : null;
    }

    /// <summary>The waiting for memory, from /proc/pressure/memory, or null when either line is not as expected.</summary>
    internal static MemoryPressure? ParsePressure(ReadOnlySpan<byte> text) =>
        ParseShares(FindLine(text, "some "u8)) is { } some && ParseShares(FindLine(text, "full "u8)) is { } full
            ? new MemoryPressure(some, full)
            : null;

    private static PressureShares? ParseShares(ReadOnlySpan<byte> line) =>
        TryShare(NextToken(ref line), "avg10="u8, out double ten) && TryShare(NextToken(ref line), "avg60="u8, out double minute)
        && TryShare(NextToken(ref line), "avg300="u8, out double five) && NextToken(ref line) is var total
        && total.StartsWith("total="u8) && TryNumber(total["total=".Length..], out long microseconds)
            ? new PressureShares(ten, minute, five, TimeSpan.FromMicroseconds(microseconds))
            : null;

    private static bool TryShare(ReadOnlySpan<byte> token, ReadOnlySpan<byte> name, out double value)
    {
        value = 0;
        return token.StartsWith(name) && Utf8Parser.TryParse(token[name.Length..], out value, out int used) && used == token.Length - name.Length;
    }

    /// <summary>The boot time, in seconds since 1970, and the number of "cpuN" lines of /proc/stat.</summary>
    internal static (long? BootTime, int Processors) ParseSystemStat(ReadOnlySpan<byte> text)
    {
        long? boot = null;
        int processors = 0;
        while (!text.IsEmpty)
        {
            var line = NextLine(ref text);
            if (line.StartsWith("cpu"u8) && line.Length > 3 && char.IsAsciiDigit((char)line[3]))
            {
                processors++;
            }
            else if (line.StartsWith("btime "u8))
            {
                var rest = line[6..];
                if (TryNumber(NextToken(ref rest), out long seconds))
                    boot = seconds;
            }
        }

        return (boot, processors);
    }

    /// <summary>
    /// The service of /proc/PID/cgroup: the last part of the path that ends in ".service", without the suffix. It is taken from
    /// the "0::" line, else from the name=systemd line. The "user@" service holds a whole session and gives null.
    /// </summary>
    internal static string? ParseService(ReadOnlySpan<byte> text)
    {
        ReadOnlySpan<byte> unified = default, named = default;
        while (!text.IsEmpty)
        {
            var line = NextLine(ref text);
            if (line.StartsWith("0::"u8))
                unified = line[3..];
            else if (line.IndexOf(":name=systemd:"u8) is var at && at >= 0)
                named = line[(at + ":name=systemd:"u8.Length)..];
        }

        var path = unified.IsEmpty ? named : unified;
        while (!path.IsEmpty)
        {
            int slash = path.LastIndexOf((byte)'/');
            var part = path[(slash + 1)..];
            if (part.EndsWith(".service"u8))
                return part.StartsWith("user@"u8) ? null : Encoding.UTF8.GetString(part[..^".service"u8.Length]);
            path = slash < 0 ? default : path[..slash];
        }

        return null;
    }

    /// <summary>Adds the listening sockets of a net/tcp or net/tcp6 table, as inode and port.</summary>
    internal static void ParseListening(ReadOnlySpan<byte> text, Dictionary<long, int> ports)
    {
        NextLine(ref text);
        while (!text.IsEmpty)
        {
            var line = NextLine(ref text);
            NextToken(ref line);
            var local = NextToken(ref line);
            NextToken(ref line);
            if (!NextToken(ref line).SequenceEqual("0A"u8))
                continue;

            // tx_queue:rx_queue, tr:tm->when, retrnsmt, uid and timeout come before the inode.
            for (int i = 0; i < 5; i++)
                NextToken(ref line);

            var hex = local[(local.LastIndexOf((byte)':') + 1)..];
            if (Utf8Parser.TryParse(hex, out int port, out int used, 'X') && used == hex.Length && TryNumber(NextToken(ref line), out long inode) && inode > 0)
                ports[inode] = port;
        }
    }

    /// <summary>The inode of a "socket:[N]" link target, or null when it is something else.</summary>
    internal static long? ParseSocket(string target) =>
        target.StartsWith("socket:[", StringComparison.Ordinal) && target.EndsWith(']')
        && long.TryParse(target.AsSpan(8, target.Length - 9), out long inode) ? inode : null;

    private static ReadOnlySpan<byte> NextLine(scoped ref ReadOnlySpan<byte> text)
    {
        int end = text.IndexOf((byte)'\n');
        var line = end < 0 ? text : text[..end];
        text = end < 0 ? default : text[(end + 1)..];
        return line;
    }

    // The rest of the first line that starts with the name, or empty.
    private static ReadOnlySpan<byte> FindLine(ReadOnlySpan<byte> text, ReadOnlySpan<byte> name)
    {
        while (!text.IsEmpty)
        {
            var line = NextLine(ref text);
            if (line.StartsWith(name))
                return line[name.Length..];
        }

        return default;
    }

    private static ReadOnlySpan<byte> NextToken(scoped ref ReadOnlySpan<byte> text)
    {
        text = text.TrimStart(" \t\n"u8);
        int end = text.IndexOfAny(" \t\n"u8);
        var token = end < 0 ? text : text[..end];
        text = text[token.Length..];
        return token;
    }

    private static bool TryNumber(ReadOnlySpan<byte> token, out long value) =>
        Utf8Parser.TryParse(token, out value, out int used) && used == token.Length && used > 0;
}
