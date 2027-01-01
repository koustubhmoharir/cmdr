using System.ComponentModel;
using System.Diagnostics;

namespace Termex.Tests;

/// <summary>
/// The surroundings of termex as a test sets them: nothing is read from this system and no launcher is started, whatever the tests run in. With no
/// variables set, programs get the current terminal.
/// </summary>
internal sealed class FakeTerminal
{
    public bool Windows { get; init; }
    public bool Sudo { get; init; }
    public Dictionary<string, string> Variables { get; } = [];
    public string? OwnerClass { get; set; }
    public string? Detected { get; set; }

    /// <summary>The full path of the running WindowsTerminal.exe, or null.</summary>
    public string? Running { get; set; }

    /// <summary>The file names that do not exist, in any folder.</summary>
    public HashSet<string> Missing { get; } = [];

    /// <summary>The full paths that do not exist, while the same name in another folder does.</summary>
    public HashSet<string> Absent { get; } = [];
    public TimeSpan ShellWait { get; init; } = TimeSpan.Zero;

    /// <summary>Every launcher start, in order.</summary>
    public List<ProcessStartInfo> Starts { get; } = [];

    /// <summary>What a launcher start gives. By default it succeeds, and a new pane of zellij is named.</summary>
    public Func<ProcessStartInfo, LauncherResult> Answer { get; set; } = start =>
        new LauncherResult(true, 0, start.ArgumentList.Contains("new-pane") ? "terminal_7\n" : "$ \n");

    /// <summary>Sets the variables of a zellij session.</summary>
    public FakeTerminal InZellij()
    {
        Variables["ZELLIJ"] = "0";
        Variables["PATH"] = Path.GetFullPath("bin");
        return this;
    }

    public static LauncherResult CannotStart() => throw new Win32Exception(2);

    public TerminalHost Host() => new()
    {
        Windows = Windows,
        Sudo = Sudo,
        Variable = name => Variables.GetValueOrDefault(name),
        ConsoleOwnerClass = () => OwnerClass,
        LocalData = Path.GetFullPath("local"),
        UserName = "ana",
        DetectShell = () => Detected,
        RunningTerminal = () => Running,
        FileExists = path => !Missing.Contains(Path.GetFileName(path)) && !Absent.Contains(path),
        ShellWait = ShellWait,
        Launch = start =>
        {
            lock (Starts) Starts.Add(start);
            return Answer(start);
        },
    };
}
