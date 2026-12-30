using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Processes.Core;

/// <summary>The calls of <see cref="WindowsProcesses"/> to Windows, for 64-bit processes. Nothing is decided here.</summary>
internal sealed unsafe partial class WindowsSystem : IWindowsSystem
{
    private const int SystemProcessInformation = 5, SystemPageFileInformation = 18, SystemProcessIdInformation = 88;
    private const int ProcessBasicInformation = 0, ProcessCommandLineInformation = 60;
    private const int InfoLengthMismatch = unchecked((int)0xC0000004), BufferTooSmall = unchecked((int)0xC0000023),
        BufferOverflow = unchecked((int)0x80000005);
    private const uint ProcessQueryLimitedInformation = 0x1000, ProcessVmRead = 0x10, TokenQuery = 0x8;
    private const int TokenUser = 1, ErrorInvalidParameter = 87, ErrorInsufficientBuffer = 122, ErrorMoreData = 234;
    private const uint ScManagerConnect = 0x1, ScManagerEnumerateService = 0x4, ServiceWin32 = 0x30, ServiceActive = 0x1;
    private const uint StillActive = 259, AllProcessorGroups = 0xFFFF;
    private const int TcpTableOwnerPidListener = 3, AddressFamilyInet = 2, AddressFamilyInet6 = 23;
    private const int LargestBuffer = 64 * 1024 * 1024;

    // Pinned, so that the pointers Windows writes into it stay right. Used by one read at a time.
    private byte[] _processes = GC.AllocateArray<byte>(1 << 20, pinned: true);

    public string ComputerName => Environment.MachineName;

    private static ulong Address(byte[] pinned) => (ulong)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(pinned));

    public WindowsBuffer ProcessList()
    {
        while (true)
        {
            int status = NtQuerySystemInformation(SystemProcessInformation, (byte*)Address(_processes), (uint)_processes.Length, out uint needed);
            if (status == 0)
                return new WindowsBuffer(_processes, needed > 0 && needed <= _processes.Length ? (int)needed : _processes.Length, Address(_processes));
            if (status != InfoLengthMismatch || _processes.Length >= LargestBuffer)
                throw new IOException($"Cannot list the processes (NtQuerySystemInformation 0x{status:X8}).");

            // Processes come and go, so there is room for a few more than were needed.
            _processes = GC.AllocateArray<byte>((int)Math.Min(LargestBuffer, Math.Max(_processes.Length * 2L, needed + 65536L)), pinned: true);
        }
    }

    public IWindowsProcess? Open(int pid, bool memory, out bool gone)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation | (memory ? ProcessVmRead : 0), false, (uint)pid);
        if (!handle.IsInvalid)
        {
            gone = false;
            return new OpenedProcess(handle);
        }

        gone = Marshal.GetLastPInvokeError() == ErrorInvalidParameter;
        handle.Dispose();
        return null;
    }

    public string? ImagePath(int pid)
    {
        // SYSTEM_PROCESS_ID_INFORMATION: the PID, and a UNICODE_STRING to fill.
        const int bytes = 2048;
        char* text = stackalloc char[bytes / 2];
        byte* info = stackalloc byte[24];
        new Span<byte>(info, 24).Clear();
        *(long*)info = pid;
        *(ushort*)(info + 10) = bytes;
        *(char**)(info + 16) = text;
        if (NtQuerySystemInformation(SystemProcessIdInformation, info, 24, out _) != 0)
            return null;

        int length = *(ushort*)(info + 8);
        return length is > 0 and <= bytes ? new string(text, 0, length / 2) : null;
    }

    public int Processors()
    {
        uint count = GetActiveProcessorCount((ushort)AllProcessorGroups);
        return count > 0 ? (int)count : Environment.ProcessorCount;
    }

    public ReadOnlySpan<byte> MemoryStatus()
    {
        var status = new byte[64];
        status[0] = 64;
        fixed (byte* start = status)
            return GlobalMemoryStatusEx(start) ? status : default;
    }

    public ReadOnlySpan<byte> Performance()
    {
        var info = new byte[104];
        fixed (byte* start = info)
            return GetPerformanceInfo(start, (uint)info.Length) ? info : default;
    }

    public WindowsBuffer? PageFiles()
    {
        for (int size = 4096; size <= 1 << 20; size *= 2)
        {
            var buffer = GC.AllocateArray<byte>(size, pinned: true);
            int status = NtQuerySystemInformation(SystemPageFileInformation, (byte*)Address(buffer), (uint)size, out uint needed);
            if (status == 0)
                return new WindowsBuffer(buffer, (int)Math.Min(needed, (uint)size), Address(buffer));
            if (status != InfoLengthMismatch)
                return null;
        }

        return null;
    }

    public IReadOnlyList<(WindowsBuffer Buffer, int Count)>? Services()
    {
        using var manager = OpenSCManager(null, null, ScManagerConnect | ScManagerEnumerateService);
        if (manager.IsInvalid)
            return null;

        var parts = new List<(WindowsBuffer, int)>();
        uint resume = 0;
        while (true)
        {
            const int size = 256 * 1024;
            var buffer = GC.AllocateArray<byte>(size, pinned: true);
            uint before = resume;
            bool done = EnumServicesStatusEx(manager, 0, ServiceWin32, ServiceActive, (byte*)Address(buffer), size, out _, out uint count, ref resume, null);
            if (!done && (Marshal.GetLastPInvokeError() != ErrorMoreData || resume == before))
                return null;

            parts.Add((new WindowsBuffer(buffer, size, Address(buffer)), (int)count));
            if (done)
                return parts;
        }
    }

    public byte[]? Listeners(bool v6)
    {
        int family = v6 ? AddressFamilyInet6 : AddressFamilyInet;
        uint size = 16 * 1024;
        for (int attempt = 0; attempt < 8 && size <= LargestBuffer; attempt++)
        {
            var table = new byte[size];
            uint error;
            fixed (byte* start = table)
                error = GetExtendedTcpTable(start, ref size, false, family, TcpTableOwnerPidListener, 0);
            if (error == 0)
                return table;
            if (error != ErrorInsufficientBuffer)
                return null;

            size += 4096;
        }

        return null;
    }

    public IReadOnlyList<(string Drive, string Device)> Drives()
    {
        var drives = new List<(string, string)>();
        char* target = stackalloc char[1024];
        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            string drive = $"{letter}:";
            // The answer is a list of targets, of which the first is the current one.
            if (QueryDosDevice(drive, target, 1024) > 0)
                drives.Add((drive, new string(target)));
        }

        return drives;
    }

    public (string Domain, string Name)? Account(byte[] sid)
    {
        const int size = 512;
        char* name = stackalloc char[size];
        char* domain = stackalloc char[size];
        uint nameLength = size, domainLength = size;
        fixed (byte* start = sid)
        {
            return LookupAccountSid(null, start, name, ref nameLength, domain, ref domainLength, out _)
                ? (new string(domain), new string(name))
                : null;
        }
    }

    public IReadOnlyList<string> WindowTitles(int pid)
    {
        var search = new WindowSearch(pid);
        var handle = GCHandle.Alloc(search);
        try
        {
            EnumWindows(&CollectTitle, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return search.Titles;
    }

    private sealed class WindowSearch(int pid)
    {
        public int Pid => pid;

        public readonly List<string> Titles = [];
    }

    [UnmanagedCallersOnly]
    private static int CollectTitle(nint window, nint parameter)
    {
        // An exception must not reach Windows.
        try
        {
            var search = (WindowSearch)GCHandle.FromIntPtr(parameter).Target!;
            GetWindowThreadProcessId(window, out uint owner);
            if (owner == (uint)search.Pid && IsWindowVisible(window))
            {
                char* text = stackalloc char[512];
                // It reads the title the system keeps, and sends the window no message.
                int length = InternalGetWindowText(window, text, 512);
                if (length > 0)
                    search.Titles.Add(new string(text, 0, Math.Min(length, 511)));
            }

            return 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private sealed class OpenedProcess(SafeProcessHandle process) : IWindowsProcess
    {
        public void Dispose() => process.Dispose();

        public long? CreateTime() => GetProcessTimes(process, out long created, out _, out _, out _) ? created : null;

        public bool Ended() => GetExitCodeProcess(process, out uint code) && code != StillActive;

        public string? CommandLine()
        {
            uint size = 4096;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var buffer = GC.AllocateArray<byte>((int)size, pinned: true);
                int status = NtQueryInformationProcess(process, ProcessCommandLineInformation, (byte*)Address(buffer), size, out uint needed);
                if (status == 0)
                {
                    // A UNICODE_STRING and its text behind it.
                    int length = BitConverter.ToUInt16(buffer, 0) & ~1;
                    ulong offset = BitConverter.ToUInt64(buffer, 8) - Address(buffer);
                    return offset <= size && (ulong)length <= size - offset
                        ? System.Text.Encoding.Unicode.GetString(buffer, (int)offset, length)
                        : null;
                }

                if (status is not (InfoLengthMismatch or BufferTooSmall or BufferOverflow) || needed > 1 << 20)
                    return null;
                size = Math.Max(size * 2, needed);
            }

            return null;
        }

        public byte[]? UserSid()
        {
            if (!OpenProcessToken(process, TokenQuery, out var token))
            {
                token.Dispose();
                return null;
            }

            using (token)
            {
                var buffer = GC.AllocateArray<byte>(256, pinned: true);
                if (!GetTokenInformation(token, TokenUser, (byte*)Address(buffer), 256, out _))
                    return null;

                // TOKEN_USER starts with the pointer to the SID, which lies behind it.
                ulong offset = BitConverter.ToUInt64(buffer, 0) - Address(buffer);
                if (offset > 256 - 8)
                    return null;
                int length = 8 + buffer[(int)offset + 1] * 4;
                return offset + (ulong)length <= 256 ? buffer.AsSpan((int)offset, length).ToArray() : null;
            }
        }

        public string? ImagePath()
        {
            const int capacity = 32768;
            var text = new char[capacity];
            uint length = capacity;
            fixed (char* start = text)
                return QueryFullProcessImageName(process, 0, start, ref length) && length is > 0 and < capacity
                    ? new string(start, 0, (int)length)
                    : null;
        }

        public string? WorkingFolder()
        {
            // A 32-bit process on 64-bit Windows keeps its folder elsewhere, and is not read.
            if (!IsWow64Process2(process, out ushort emulated, out _) || emulated != 0)
                return null;

            byte* basic = stackalloc byte[48];
            if (NtQueryInformationProcess(process, ProcessBasicInformation, basic, 48, out _) != 0)
                return null;

            return WindowsParsers.WorkingFolder(*(ulong*)(basic + 8), Read);
        }

        private bool Read(ulong address, Span<byte> into)
        {
            fixed (byte* start = into)
            {
                return ReadProcessMemory(process, (nint)address, start, (nuint)into.Length, out nuint read) && read == (nuint)into.Length;
            }
        }
    }

    private sealed class ServiceManagerHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ServiceManagerHandle() : base(true) { }

        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [LibraryImport("ntdll.dll")]
    private static partial int NtQuerySystemInformation(int kind, byte* buffer, uint size, out uint needed);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(SafeProcessHandle process, int kind, byte* buffer, uint size, out uint needed);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle process, out uint code);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, char* name, ref uint size);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWow64Process2(SafeProcessHandle process, out ushort processMachine, out ushort nativeMachine);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadProcessMemory(SafeProcessHandle process, nint address, byte* buffer, nuint size, out nuint read);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetActiveProcessorCount(ushort group);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(byte* status);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint QueryDosDevice(string name, char* target, uint size);

    [LibraryImport("psapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPerformanceInfo(byte* info, uint size);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(SafeAccessTokenHandle token, int kind, byte* buffer, uint size, out uint needed);

    [LibraryImport("advapi32.dll", EntryPoint = "LookupAccountSidW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupAccountSid(string? computer, byte* sid, char* name, ref uint nameLength, char* domain, ref uint domainLength, out int use);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial ServiceManagerHandle OpenSCManager(string? machine, string? database, uint access);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);

    [LibraryImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumServicesStatusEx(ServiceManagerHandle manager, int level, uint type, uint state, byte* buffer, uint size,
        out uint needed, out uint count, ref uint resume, string? group);

    [LibraryImport("iphlpapi.dll")]
    private static partial uint GetExtendedTcpTable(byte* table, ref uint size, [MarshalAs(UnmanagedType.Bool)] bool order, int family, int kind, uint reserved);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint parameter);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    private static partial int InternalGetWindowText(nint window, char* text, int size);
}
