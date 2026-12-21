using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Services.Core;

internal sealed class NativeWindowsServiceControl : IWindowsServiceControl
{
    private const uint ScManagerConnect = 0x1, ScManagerEnumerateService = 0x4;
    private const uint ServiceQueryConfig = 0x1, ServiceQueryStatus = 0x4;
    private const uint ServiceStart = 0x10, ServiceStop = 0x20;
    private const uint Win32Service = 0x30, AllServiceStates = 3;
    private const int ErrorMoreData = 234;
    private const uint PageSize = 256 * 1024;
    private readonly Dictionary<string, (DateTime Time, string Startup, string Description, string Publisher)> metadata = new(StringComparer.OrdinalIgnoreCase);
    private readonly object gate = new();
    public IReadOnlyList<WindowsServiceSnapshot> List(CancellationToken ct)
    {
        using var scm = OpenManager();
        uint resume = 0;
        var buffer = Marshal.AllocHGlobal((int)PageSize);
        try
        {
            var rows = new List<WindowsServiceSnapshot>();
            int size = Marshal.SizeOf<Native.EnumStatus>();
            bool more;
            do
            {
                ct.ThrowIfCancellationRequested();
                uint previousResume = resume;
                bool success = Native.EnumServicesStatusEx(scm, 0, Win32Service, AllServiceStates,
                    buffer, PageSize, out _, out uint count, ref resume, null);
                int error = success ? 0 : Marshal.GetLastWin32Error();
                if (!success && error != ErrorMoreData) throw new Win32Exception(error);
                if (!success && resume == previousResume) throw new Win32Exception(error);
                for (int i = 0; i < count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = Marshal.PtrToStructure<Native.EnumStatus>(IntPtr.Add(buffer, i * size));
                    string name = Marshal.PtrToStringUni(entry.Name) ?? "";
                    string display = Marshal.PtrToStringUni(entry.Display) ?? "";
                    var (startup, description, publisher) = Metadata(scm, name);
                    rows.Add(Snapshot(name, display, entry.Status, startup, description, publisher));
                }
                more = !success;
            } while (more);
            return rows;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    private (string, string, string) Metadata(SafeServiceHandle scm, string name)
    {
        lock (gate)
        {
            if (metadata.TryGetValue(name, out var cached) && DateTime.UtcNow - cached.Time < TimeSpan.FromMinutes(5))
                return (cached.Startup, cached.Description, cached.Publisher);
            string startup = "unknown", description = "", publisher = "";
            using var service = Native.OpenService(scm, name, ServiceQueryConfig);
            if (!service.IsInvalid)
            {
                (startup, description, publisher) = ReadConfig(service, publisherServiceName: name);
            }
            metadata[name] = (DateTime.UtcNow, startup, description, publisher);
            return (startup, description, publisher);
        }
    }
    private static (string, string, string) ReadConfig(SafeServiceHandle service, bool requireStartup = false, string? publisherServiceName = null)
    {
        string startup = "unknown", description = "", publisher = "";
        Native.QueryServiceConfig(service, IntPtr.Zero, 0, out uint needed);
        int configError = Marshal.GetLastWin32Error();
        if (needed > 0)
        {
            var ptr = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (Native.QueryServiceConfig(service, ptr, needed, out _))
                {
                    var config = Marshal.PtrToStructure<Native.Config>(ptr);
                    if (publisherServiceName != null)
                        publisher = WindowsPublisher.Read(publisherServiceName, Marshal.PtrToStringUni(config.BinaryPath) ?? "");
                    startup = config.StartType switch { 2 => "automatic", 3 => "manual", 4 => "disabled", _ => "unknown" };
                    configError = 13; // Unknown startup type: invalid data.
                }
                else configError = Marshal.GetLastWin32Error();
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        if (requireStartup && startup == "unknown")
            throw new Win32Exception(configError, "Unable to determine service startup type.");
        Native.QueryServiceConfig2(service, 1, IntPtr.Zero, 0, out needed);
        if (needed > 0)
        {
            var ptr = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (Native.QueryServiceConfig2(service, 1, ptr, needed, out _))
                    description = Marshal.PtrToStringUni(Marshal.ReadIntPtr(ptr)) ?? "";
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        return (startup, description, publisher);
    }
    public IWindowsServiceHandle Open(string name, ServiceAction action)
    {
        using var scm = OpenManager(false);
        uint rights = ServiceQueryStatus;
        if (action is ServiceAction.Start or ServiceAction.Restart) rights |= ServiceStart | ServiceQueryConfig;
        if (action is ServiceAction.Stop or ServiceAction.Restart) rights |= ServiceStop;
        var service = Native.OpenService(scm, name, rights);
        if (service.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            service.Dispose();
            throw new Win32Exception(error);
        }
        return new Handle(service, name);
    }
    private static SafeServiceHandle OpenManager(bool enumerate = true)
    {
        uint rights = ScManagerConnect | (enumerate ? ScManagerEnumerateService : 0);
        var handle = Native.OpenSCManager(null, null, rights);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }
        return handle;
    }
    private static WindowsServiceSnapshot Snapshot(string name, string display, Native.Status status, string startup, string description, string publisher = "") => new(name, display, status.Type, status.State, status.Controls, status.Pid, startup, description, status.Win32Exit, publisher);
    private sealed class Handle(SafeServiceHandle service, string name) : IWindowsServiceHandle
    {
        public WindowsServiceSnapshot Query(bool includeConfig = false)
        {
            if (!Native.QueryServiceStatusEx(service, 0, out var status, (uint)Marshal.SizeOf<Native.Status>(), out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var (startup, description, _) = includeConfig ? ReadConfig(service, true) : ("unknown", "", "");
            return Snapshot(name, "", status, startup, description);
        }
        public void Start()
        {
            if (!Native.StartService(service, 0, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        public void Stop()
        {
            if (!Native.ControlService(service, 1, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        public void Dispose() => service.Dispose();
    }
}
internal sealed class SafeServiceHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private SafeServiceHandle() : base(true) { }
    protected override bool ReleaseHandle() => Native.CloseServiceHandle(handle);
}
internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] internal struct Status { public uint Type, State, Controls, Win32Exit, ServiceExit, Checkpoint, WaitHint, Pid, Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct BasicStatus { public uint Type, State, Controls, Win32Exit, ServiceExit, Checkpoint, WaitHint; }
    [StructLayout(LayoutKind.Sequential)] internal struct EnumStatus { public IntPtr Name, Display; public Status Status; }
    [StructLayout(LayoutKind.Sequential)] internal struct Config { public uint Type, StartType, ErrorControl; public IntPtr BinaryPath, LoadOrderGroup; public uint TagId; public IntPtr Dependencies, Account, Display; }
    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeServiceHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern SafeServiceHandle OpenService(SafeServiceHandle scm, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool EnumServicesStatusEx(SafeServiceHandle scm, int info, uint type, uint state, IntPtr buffer, uint size, out uint needed, out uint count, ref uint resume, string? group);
    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfigW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryServiceConfig(SafeServiceHandle service, IntPtr buffer, uint size, out uint needed);
    [DllImport("advapi32.dll", EntryPoint = "QueryServiceConfig2W", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryServiceConfig2(SafeServiceHandle service, uint level, IntPtr buffer, uint size, out uint needed);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool QueryServiceStatusEx(SafeServiceHandle service, int level, out Status status, uint size, out uint needed);
    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool StartService(SafeServiceHandle service, uint count, IntPtr args);
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ControlService(SafeServiceHandle service, uint control, out BasicStatus status);
}
