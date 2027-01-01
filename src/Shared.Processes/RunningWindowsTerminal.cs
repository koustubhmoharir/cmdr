using Shared.Core;

namespace Shared.Processes;

/// <summary>
/// The program of the Windows Terminal that this process runs in: the one that owns the console's window when that is a Terminal's, else the nearest
/// ancestor that is WindowsTerminal.exe. termex and smgr both start their tabs with it, so that a tab opens in the window they run in.
/// </summary>
/// <remarks>NOT VERIFIED ON WINDOWS: the native reading was written without a Windows machine to run it on.</remarks>
public static class RunningWindowsTerminal
{
    /// <summary>The full path of the running WindowsTerminal.exe, or null when this is not in Windows Terminal or it is not known. Always null off Windows.</summary>
    public static string? Find() => WindowsTerminal.OwnerProgram() ?? AncestorShell.FindWhere(WindowsTerminal.IsProgram);
}
