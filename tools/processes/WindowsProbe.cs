using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace ProcessProbe;

internal sealed record Row(int Pid, int Parent, long Started, string Name, long PrivateSet, long WorkingSet, long Commit, long Cpu, long Io);

[SupportedOSPlatform("windows")]
internal static unsafe class WindowsProbe
{
    internal static void Run()
    {
        using var identity = WindowsIdentity.GetCurrent();
        Console.WriteLine($"Administrator: {new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)}");

        List(); // the first call includes the JIT
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 9; i++) List();
        var rows = List();
        Console.WriteLine($"List: {rows.Count} processes, {clock.Elapsed.TotalMilliseconds / 10:0.0} ms a read");
        Console.WriteLine($"Private working set known: {rows.Count(r => r.PrivateSet > 0)}, sum {Mb(rows.Sum(r => r.PrivateSet))}; working set known: {rows.Count(r => r.WorkingSet > 0)}");
        var byPid = rows.ToDictionary(r => r.Pid);
        Console.WriteLine($"Parent alive and older: {rows.Count(r => byPid.TryGetValue(r.Parent, out var p) && p.Pid != r.Pid && p.Started <= r.Started)}, "
            + $"PID reused by a younger process: {rows.Count(r => byPid.TryGetValue(r.Parent, out var p) && p.Started > r.Started)}");

        clock.Restart();
        Counts("Command line", rows, r => CommandLine(r.Pid).Error);
        Console.WriteLine($"  {clock.Elapsed.TotalMilliseconds:0.0} ms for all");
        Counts("User, from the token", rows, r => User(r.Pid).Error);
        clock.Restart();
        Counts("Program path, without opening the process", rows, r => ImagePath(r.Pid));
        Console.WriteLine($"  {clock.Elapsed.TotalMilliseconds:0.0} ms for all");
        SessionUsers();
        foreach (int family in new[] { 2, 23 })
        {
            clock.Restart();
            Console.WriteLine($"Listening TCP {(family == 2 ? "v4" : "v6")}: {Listeners(family)} ports, {clock.Elapsed.TotalMilliseconds:0.0} ms");
        }

        VirtualMachine();
    }

    internal static void VirtualMachine()
    {
        // Whether Windows holds the memory that Linux says it uses, or only the working set of vmmem.
        byte* memory = stackalloc byte[64];
        *(uint*)memory = 64;
        if (GlobalMemoryStatusEx(memory) != 0)
            Console.WriteLine($"Physical memory: {Mb(*(long*)(memory + 8))}, in use {Mb(*(long*)(memory + 8) - *(long*)(memory + 16))}; working sets of all processes {Mb(List().Sum(r => r.WorkingSet))}");
        var before = List();
        Thread.Sleep(1000);
        var after = List();
        var machines = after.Where(r => r.Name.StartsWith("vmmem", StringComparison.OrdinalIgnoreCase)).ToList();
        if (machines.Count == 0) Console.WriteLine("No vmmem process");
        foreach (var vm in machines)
        {
            long cpu = vm.Cpu - (before.FirstOrDefault(r => r.Pid == vm.Pid && r.Started == vm.Started)?.Cpu ?? vm.Cpu);
            string parent = after.FirstOrDefault(r => r.Pid == vm.Parent)?.Name ?? "gone";
            Console.WriteLine($"{vm.Name}: private set {Mb(vm.PrivateSet)}, working set {Mb(vm.WorkingSet)}, commit {Mb(vm.Commit)}, "
                + $"CPU {100.0 * cpu / TimeSpan.TicksPerSecond / Environment.ProcessorCount:0.0}% of the machine, disk counter {Mb(vm.Io)}, parent {parent}");
        }
    }

    internal static string Mb(long bytes) => $"{bytes / 1048576.0:0} MB";

    private static void Counts(string what, List<Row> rows, Func<Row, int> read)
    {
        var results = rows.Where(r => r.Pid > 4).GroupBy(read).OrderBy(g => g.Key);
        Console.WriteLine($"{what}: " + string.Join(", ", results.Select(g => g.Key == 0 ? $"{g.Count()} known" : $"{g.Count()} error 0x{g.Key:X}")));
    }

    // SYSTEM_PROCESS_INFORMATION of 64-bit Windows, by its offsets.
    internal static List<Row> List()
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("Run the 64-bit .NET.");
        uint size = 1 << 20;
        while (true)
        {
            byte* buffer = (byte*)NativeMemory.Alloc(size);
            try
            {
                int status = NtQuerySystemInformation(5, buffer, size, out uint needed);
                if (status == unchecked((int)0xC0000004)) { size = Math.Max(size * 2, needed + 65536); continue; }
                if (status != 0) throw new Win32Exception($"NtQuerySystemInformation 0x{status:X8}");
                var rows = new List<Row>();
                for (byte* p = buffer; ; p += *(uint*)p)
                {
                    string name = *(char**)(p + 64) == null ? "Idle" : new string(*(char**)(p + 64), 0, *(ushort*)(p + 56) / 2);
                    rows.Add(new((int)*(long*)(p + 80), (int)*(long*)(p + 88), *(long*)(p + 32), name, *(long*)(p + 8), *(long*)(p + 144),
                        *(long*)(p + 200), *(long*)(p + 40) + *(long*)(p + 48), *(long*)(p + 232) + *(long*)(p + 240)));
                    if (*(uint*)p == 0) return rows;
                }
            }
            finally { NativeMemory.Free(buffer); }
        }
    }

    // ProcessCommandLineInformation: a UNICODE_STRING and its text. It needs only PROCESS_QUERY_LIMITED_INFORMATION.
    internal static (string? Text, int Error) CommandLine(int pid)
    {
        nint process = OpenProcess(0x1000, 0, (uint)pid);
        if (process == 0) return (null, Marshal.GetLastPInvokeError());
        uint size = 70000;
        byte* buffer = (byte*)NativeMemory.Alloc(size);
        try
        {
            int status = NtQueryInformationProcess(process, 60, buffer, size, out _);
            return status != 0 ? (null, status) : (new string(*(char**)(buffer + 8), 0, *(ushort*)buffer / 2), 0);
        }
        finally { NativeMemory.Free(buffer); CloseHandle(process); }
    }

    internal static (string? Sid, int Error) User(int pid)
    {
        nint process = OpenProcess(0x1000, 0, (uint)pid);
        if (process == 0) return (null, Marshal.GetLastPInvokeError());
        try
        {
            if (OpenProcessToken(process, 8, out nint token) == 0) return (null, Marshal.GetLastPInvokeError());
            try
            {
                byte* buffer = stackalloc byte[256];
                if (GetTokenInformation(token, 1, buffer, 256, out _) == 0) return (null, Marshal.GetLastPInvokeError());
                return (new SecurityIdentifier(*(nint*)buffer).Value, 0);
            }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    // SystemProcessIdInformation: a PID and a UNICODE_STRING to fill.
    private static int ImagePath(int pid)
    {
        char* text = stackalloc char[1024];
        byte* info = stackalloc byte[24];
        new Span<byte>(info, 24).Clear();
        *(long*)info = pid;
        *(ushort*)(info + 10) = 2048;
        *(char**)(info + 16) = text;
        return NtQuerySystemInformation(88, info, 24, out _);
    }

    private static void SessionUsers()
    {
        if (WTSEnumerateProcesses(0, 0, 1, out byte* list, out uint count) == 0)
        {
            Console.WriteLine($"User, from the session list: error {Marshal.GetLastPInvokeError()}");
            return;
        }

        int known = 0;
        for (uint i = 0; i < count; i++) if (*(nint*)(list + i * 24 + 16) != 0) known++;
        WTSFreeMemory(list);
        Console.WriteLine($"User, from the session list: {known} of {count} known");
    }

    private static uint Listeners(int family)
    {
        uint size = 0;
        uint error = GetExtendedTcpTable(null, ref size, 0, family, 3, 0);
        for (int i = 0; i < 5 && error == 122; i++)
        {
            size += 4096;
            byte* buffer = (byte*)NativeMemory.Alloc(size);
            error = GetExtendedTcpTable(buffer, ref size, 0, family, 3, 0);
            uint count = error == 0 ? *(uint*)buffer : 0;
            NativeMemory.Free(buffer);
            if (error == 0) return count;
        }

        throw new Win32Exception((int)error);
    }

    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);
    [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(nint process, int kind, byte* buffer, uint size, out uint needed);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, int inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern int GlobalMemoryStatusEx(byte* status);
    [DllImport("kernel32.dll")] private static extern int CloseHandle(nint handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern int OpenProcessToken(nint process, uint access, out nint token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern int GetTokenInformation(nint token, int kind, byte* buffer, uint size, out uint needed);
    [DllImport("wtsapi32.dll", EntryPoint = "WTSEnumerateProcessesW", SetLastError = true)]
    private static extern int WTSEnumerateProcesses(nint server, uint reserved, uint version, out byte* list, out uint count);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(byte* memory);
    [DllImport("iphlpapi.dll")] private static extern uint GetExtendedTcpTable(byte* table, ref uint size, int order, int family, int kind, uint reserved);
}
