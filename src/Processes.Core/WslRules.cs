namespace Processes.Core;

/// <summary>What is told from the processes about WSL.</summary>
public static class WslRules
{
    // The programs of a distro's small services, and of systemd when its path is not known.
    private static readonly HashSet<string> Services = new(StringComparer.Ordinal)
    {
        "dbus-daemon", "dbus-broker", "dbus-broker-launch", "agetty", "login", "cron", "crond", "rsyslogd", "polkitd", "chronyd",
        "NetworkManager", "unattended-upgrades", "wsl-pro-service", "snapd", "udevd",
    };

    // Names as the system has them, cut to 15 bytes.
    private static readonly HashSet<string> Names = new(Services.Select(name => name.Length > 15 ? name[..15] : name), StringComparer.Ordinal)
    {
        "init", "SessionLeader", "plan9", "systemd", "(sd-pam)", "unattended-upgr",
    };

    /// <summary>
    /// Whether a process of a distro is one that the distro runs by itself: PID 1, WSL's own, systemd and the usual small
    /// services. The path of the program decides where it is known, and the name otherwise.
    /// </summary>
    public static bool IsOwn(ProcessInfo process)
    {
        if (process.Key.Pid == 1)
            return true;

        if (process.Program is not { Length: > 0 } program)
        {
            string name = process.Name;
            return Names.Contains(name) || name.StartsWith("Relay(", StringComparison.Ordinal)
                || name.StartsWith("init(", StringComparison.Ordinal) || name.StartsWith("systemd-", StringComparison.Ordinal);
        }

        if (program == "/init" || Under(program, "/usr/lib/systemd/") || Under(program, "/lib/systemd/"))
            return true;

        // A program of the same name elsewhere is someone's own.
        bool installed = !Under(program, "/usr/local/")
            && (Under(program, "/usr/") || Under(program, "/bin/") || Under(program, "/sbin/") || Under(program, "/lib/") || Under(program, "/snap/"));
        if (!installed)
            return false;

        string file = program[(program.LastIndexOf('/') + 1)..];
        // These are scripts, so their program is Python's.
        return Services.Contains(file)
            || file.StartsWith("python", StringComparison.Ordinal)
                && process.Arguments?.Any(argument => Under(argument, "/usr/share/unattended-upgrades/") || argument == "/usr/bin/networkd-dispatcher") == true;
    }

    /// <summary>
    /// Whether nothing but the distro's own processes runs in it. Those that have ended count as nothing. With systemd, WSL keeps a
    /// session of the user open by a login, whose shell is no use as long as it runs nothing. The shells of the user's terminals are
    /// not started by login.
    /// </summary>
    public static bool OnlyOwn(IReadOnlyList<ProcessInfo> processes)
    {
        var live = processes.Where(process => !process.Exited).ToList();
        var logins = live.Where(process => IsOwn(process) && IsLogin(process)).Select(process => process.Key.Pid).ToHashSet();
        var parents = live.Select(process => process.ParentPid).ToHashSet();
        return live.TrueForAll(process => IsOwn(process) || (logins.Contains(process.ParentPid) && !parents.Contains(process.Key.Pid)));
    }

    private static bool IsLogin(ProcessInfo process) =>
        process.Program is { Length: > 0 } program ? program.EndsWith("/login", StringComparison.Ordinal) : process.Name == "login";

    /// <summary>Whether a process of Windows has a name of the virtual machine of WSL.</summary>
    public static bool IsVirtualMachine(ProcessInfo process) => process.Key.System.Length == 0 && (Is(process, "vmmemWSL") || Is(process, "vmmem"));

    /// <summary>
    /// The process of Windows that is the virtual machine of WSL: vmmemWSL, else the only vmmem while distros run, as other
    /// virtual machines have that name too. Null when there is none.
    /// </summary>
    public static ProcessInfo? VirtualMachine(IReadOnlyList<ProcessInfo> windows, bool distrosRun)
    {
        if (windows.FirstOrDefault(process => process.Key.System.Length == 0 && Is(process, "vmmemWSL")) is { } named)
            return named;
        if (!distrosRun)
            return null;

        var others = windows.Where(process => process.Key.System.Length == 0 && Is(process, "vmmem")).Take(2).ToList();
        return others.Count == 1 ? others[0] : null;
    }

    private static bool Is(ProcessInfo process, string name)
    {
        ReadOnlySpan<char> own = process.Name;
        if (own.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            own = own[..^4];
        return own.Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Under(string path, string folder) => path.StartsWith(folder, StringComparison.Ordinal);
}
