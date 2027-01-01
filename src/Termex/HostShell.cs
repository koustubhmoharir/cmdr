namespace Termex;

/// <summary>How a shell reads a command: what decides its options and how a path is quoted for it.</summary>
internal enum ShellKind { Posix, PowerShell, Cmd }

/// <summary>The shell that Open shell starts and Run command gives the command to.</summary>
/// <param name="Path">The program, which is a full path unless only its name is known.</param>
/// <param name="Kind">How it reads a command.</param>
/// <param name="Name">What the Run command dialog calls it.</param>
/// <param name="Detected">On Windows, whether termex was started from it, rather than it being the fallback.</param>
internal sealed record HostShell(string Path, ShellKind Kind, string Name, bool Detected = false)
{
    /// <summary>The shell at a path, with the kind and the name that the file name says.</summary>
    public static HostShell At(string path, bool detected = false)
    {
        // Both separators, so that a Windows path is read the same on any system.
        string name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        ShellKind kind = name.ToLowerInvariant() switch
        {
            "pwsh" or "powershell" => ShellKind.PowerShell,
            "cmd" => ShellKind.Cmd,
            _ => ShellKind.Posix,
        };
        return new HostShell(path, kind, name, detected);
    }
}
