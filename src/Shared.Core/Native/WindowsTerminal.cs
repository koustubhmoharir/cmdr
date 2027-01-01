using System.Runtime.InteropServices;

namespace Shared.Core;

/// <summary>What smgr and termex share about Windows Terminal: whether they run in it, where its program is and how its command line is escaped.</summary>
public static partial class WindowsTerminal
{
    /// <summary>The class of the window of Windows Terminal.</summary>
    public const string WindowClass = "CASCADIA_HOSTING_WINDOW_CLASS";

    private const uint RootOwner = 3;
    private const int ClassNameLength = 256;

    /// <summary>
    /// Whether this is Windows Terminal, from the variable it sets for what it runs and the class of the window that owns the console. The class is
    /// also right when Windows Terminal is the default terminal, which does not set its variable then.
    /// </summary>
    /// <param name="session">The value of WT_SESSION, or null.</param>
    /// <param name="consoleOwnerClass">Reads the class of the console owner window (see <see cref="ConsoleOwnerClass"/>).</param>
    public static bool Detected(string? session, Func<string?> consoleOwnerClass) =>
        !string.IsNullOrEmpty(session) || consoleOwnerClass() == WindowClass;

    /// <summary>The path of wt.exe, the app execution alias, under the user's local application data.</summary>
    public static string ProgramPath(string localData) => Path.Combine(localData, "Microsoft", "WindowsApps", "wt.exe");

    /// <summary>One argument for wt.exe. A semicolon separates the commands of Windows Terminal, also inside an argument.</summary>
    public static string Escape(string argument) => argument.Replace(";", "\\;");

    /// <summary>The class of the window that owns the console, or null when there is none, and always off Windows.</summary>
    public static unsafe string? ConsoleOwnerClass()
    {
        if (!OperatingSystem.IsWindows()) return null;
        nint console = GetConsoleWindow();
        if (console == 0) return null;
        nint owner = GetAncestor(console, RootOwner);
        if (owner == 0) return null;
        char* name = stackalloc char[ClassNameLength];
        int length = GetClassName(owner, name, ClassNameLength);
        return length > 0 ? new string(name, 0, length) : null;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetConsoleWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint window, char* name, int size);
}
