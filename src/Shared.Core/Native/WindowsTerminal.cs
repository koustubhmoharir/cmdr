using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>What smgr and termex share about Windows Terminal: whether they run in it, where its program is and how its command line is escaped.</summary>
public static partial class WindowsTerminal
{
    /// <summary>The class of the window of Windows Terminal.</summary>
    public const string WindowClass = "CASCADIA_HOSTING_WINDOW_CLASS";

    private const string ProgramName = "WindowsTerminal.exe";
    private const uint RootOwner = 3;
    private const int ClassNameLength = 256;
    private const int PathCapacity = 32768;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>
    /// Whether this is Windows Terminal, from the variable it sets for what it runs and the class of the window that owns the console. The class is
    /// also right when Windows Terminal is the default terminal, which does not set its variable then.
    /// </summary>
    /// <param name="session">The value of WT_SESSION, or null.</param>
    /// <param name="consoleOwnerClass">Reads the class of the console owner window (see <see cref="ConsoleOwnerClass"/>).</param>
    public static bool Detected(string? session, Func<string?> consoleOwnerClass) =>
        !string.IsNullOrEmpty(session) || consoleOwnerClass() == WindowClass;

    /// <summary>
    /// The program that starts a tab: the wt.exe in the folder of the running Windows Terminal, else its WindowsTerminal.exe, which takes the same
    /// arguments, so that the tab opens in that Terminal and not in another one. A packaged Terminal cannot be started by its path, and neither can
    /// one that is not known, so the app execution alias under the user's local application data is used for them.
    /// </summary>
    /// <param name="localData">The user's local application data folder.</param>
    /// <param name="running">The full path of the running WindowsTerminal.exe, or null when it is not known.</param>
    /// <param name="fileExists">Whether a file exists.</param>
    public static string ProgramPath(string localData, string? running, Func<string, bool> fileExists)
    {
        if (running is null || IsPackaged(running)) return Path.Combine(localData, "Microsoft", "WindowsApps", "wt.exe");

        // The path is split by its backslashes by hand, since the tests run on a system with other separators.
        int slash = running.LastIndexOf('\\');
        string wt = (slash < 0 ? string.Empty : running[..slash]) + "\\wt.exe";
        return fileExists(wt) ? wt : running;
    }

    /// <summary>Whether a path is in the WindowsApps folder, where the packaged Terminal is, in any case.</summary>
    /// <param name="path">A full Windows path.</param>
    public static bool IsPackaged(string path) => path.Contains("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a path is the program of Windows Terminal, WindowsTerminal.exe, in any folder and in any case.</summary>
    /// <param name="path">A full Windows path.</param>
    public static bool IsProgram(string path)
    {
        int slash = path.LastIndexOfAny(['\\', '/']);
        return string.Equals(path[(slash + 1)..], ProgramName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One argument for wt.exe. A semicolon separates the commands of Windows Terminal, also inside an argument.</summary>
    public static string Escape(string argument) => argument.Replace(";", "\\;");

    /// <summary>The class of the window that owns the console, or null when there is none, and always off Windows.</summary>
    public static unsafe string? ConsoleOwnerClass()
    {
        if (!OperatingSystem.IsWindows()) return null;
        nint owner = ConsoleOwner();
        return owner == 0 ? null : ClassOf(owner);
    }

    /// <summary>
    /// The full path of the program of the window that owns the console, when that window is one of Windows Terminal and its program is
    /// WindowsTerminal.exe. Null otherwise, and always off Windows.
    /// </summary>
    /// <remarks>NOT VERIFIED ON WINDOWS: the native reading was written without a Windows machine to run it on.</remarks>
    public static unsafe string? OwnerProgram()
    {
        if (!OperatingSystem.IsWindows()) return null;
        nint owner = ConsoleOwner();
        if (owner == 0 || ClassOf(owner) != WindowClass) return null;
        GetWindowThreadProcessId(owner, out uint processId);
        if (processId == 0) return null;

        nint process = OpenProcess(ProcessQueryLimitedInformation, 0, processId);
        if (process == 0) return null;
        try
        {
            var buffer = new char[PathCapacity];
            uint size = PathCapacity;
            fixed (char* chars = buffer)
            {
                if (QueryFullProcessImageNameW(process, 0, (nint)chars, ref size) == 0) return null;
            }

            string path = new string(buffer, 0, (int)size);
            return IsProgram(path) ? path : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    // The window that owns the console's window, or 0 when there is none.
    private static nint ConsoleOwner()
    {
        nint console = GetConsoleWindow();
        return console == 0 ? 0 : GetAncestor(console, RootOwner);
    }

    private static unsafe string? ClassOf(nint window)
    {
        char* name = stackalloc char[ClassNameLength];
        int length = GetClassName(window, name, ClassNameLength);
        return length > 0 ? new string(name, 0, length) : null;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint window, char* name, int size);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, int inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    private static partial int QueryFullProcessImageNameW(nint process, uint flags, nint buffer, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CloseHandle(nint handle);
}
