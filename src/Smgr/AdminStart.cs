using System.ComponentModel;
using System.Diagnostics;
using Services.Core;
using Shared.Core;
using Shared.Processes;

namespace Smgr;

/// <summary>What a smgr that is started as administrator opens.</summary>
/// <param name="Tab">The tab, or null when none was named.</param>
/// <param name="Argument">What the tab is opened with, as a full path, or null for its default.</param>
internal sealed record AdminTarget(FixedTab? Tab, string? Argument)
{
    /// <summary>The command line after the program. Never the option that asks for the rights, so that a start cannot loop.</summary>
    public IReadOnlyList<string> Arguments => Tab == null ? [] : Argument == null ? [Tab.Command] : [Tab.Command, Argument];
}

/// <summary>
/// Starts smgr again with the rights of an administrator: with sudo in the same terminal on Linux, and through UAC on Windows,
/// in a new window of Windows Terminal when this one runs in Windows Terminal. The commands are made by pure functions, and what
/// asks the system or starts a program can be replaced.
/// </summary>
internal sealed class AdminStart
{
    /// <summary>The option of the command line, which goes before the name of the tab.</summary>
    internal const string Option = "--admin";

    private const int RefusedByUser = 1223;

    /// <summary>Whether this smgr already has the rights.</summary>
    public required bool Elevated { get; init; }

    public required bool Windows { get; init; }

    /// <summary>The full path of the running program, which is dotnet for 'dotnet smgr.dll', or null when it is not known.</summary>
    public required string? ProgramPath { get; init; }

    /// <summary>The first command-line value of the process, which is the assembly under dotnet.</summary>
    public required string? Assembly { get; init; }

    public required Func<string> CurrentFolder { get; init; }

    public required string LocalData { get; init; }

    /// <summary>The variable that Windows Terminal sets for what it runs.</summary>
    public required Func<string?> TerminalSession { get; init; }

    /// <summary>The class of the window that owns the console, or null when there is none.</summary>
    public required Func<string?> ConsoleOwnerClass { get; init; }

    /// <summary>The full path of the running WindowsTerminal.exe, or null when it is not known (see <see cref="WindowsTerminal.ProgramPath"/>).</summary>
    public required Func<string?> RunningTerminal { get; init; }

    /// <summary>Whether a file exists, for the program of the tab.</summary>
    public required Func<string, bool> FileExists { get; init; }

    /// <summary>Runs a program in the terminal, waits for it and gives its exit code.</summary>
    public required Func<ProcessStartInfo, int> RunAndWait { get; init; }

    /// <summary>Starts a program through the shell of Windows, without waiting for it to end.</summary>
    public required Action<ProcessStartInfo> Start { get; init; }

    public static AdminStart ForThisSystem() => new()
    {
        Elevated = Environment.IsPrivilegedProcess,
        Windows = OperatingSystem.IsWindows(),
        ProgramPath = Environment.ProcessPath,
        Assembly = Environment.GetCommandLineArgs()[0],
        CurrentFolder = () => Environment.CurrentDirectory,
        LocalData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        TerminalSession = () => Environment.GetEnvironmentVariable("WT_SESSION"),
        ConsoleOwnerClass = WindowsTerminal.ConsoleOwnerClass,
        RunningTerminal = RunningWindowsTerminal.Find,
        FileExists = File.Exists,
        RunAndWait = RunInThisTerminal,
        Start = StartOfShell,
    };

    /// <summary>
    /// Runs the elevated smgr for the command line, which ends this one. On Linux it gets this terminal and its exit code is
    /// returned. Returns 1, with a line on <paramref name="stderr"/>, when it could not be started.
    /// </summary>
    public int Run(AdminTarget target, TextWriter stderr)
    {
        if (!Windows) return RunWithSudo(target, stderr);
        if (StartElevated(target) is not { } failure) return 0;
        stderr.WriteLine("smgr: " + failure);
        return 1;
    }

    /// <summary>Runs smgr with sudo in this terminal, and returns its exit code.</summary>
    public int RunWithSudo(AdminTarget target, TextWriter stderr)
    {
        try
        {
            return RunAndWait(SudoCommand(Launch(), target.Arguments));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            stderr.WriteLine($"smgr: Cannot run sudo: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Starts the elevated smgr of Windows, after the user agreed. Returns null when it was started, and otherwise why it was not.
    /// A refusal is not followed by another prompt.
    /// </summary>
    public string? StartElevated(AdminTarget target)
    {
        try
        {
            var launch = Launch();
            var folder = CurrentFolder();
            if (InWindowsTerminal())
            {
                try
                {
                    string terminal = WindowsTerminal.ProgramPath(LocalData, RunningTerminal(), FileExists);
                    Start(TerminalCommand(terminal, folder, launch, target.Arguments));
                    return null;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception { NativeErrorCode: not RefusedByUser })
                {
                    // Without Windows Terminal it runs in a window of its own.
                }
            }

            Start(WindowCommand(folder, launch, target.Arguments));
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == RefusedByUser)
        {
            return ElevationCancelledException.Text;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return $"Cannot start smgr as administrator: {ex.Message}";
        }
    }

    /// <summary>True also when Windows Terminal is the default terminal, which does not set its variable then.</summary>
    internal bool InWindowsTerminal() => WindowsTerminal.Detected(TerminalSession(), ConsoleOwnerClass);

    private IReadOnlyList<string> Launch() =>
        ServiceElevation.Launch(ProgramPath ?? throw new InvalidOperationException("Unknown executable."), Assembly);

    /// <summary>The start of smgr under sudo. It takes the full path, as sudo's own search path has not the user's folders.</summary>
    internal static ProcessStartInfo SudoCommand(IReadOnlyList<string> launch, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(LinuxCommands.Sudo) { UseShellExecute = false };
        foreach (string argument in (IEnumerable<string>)["--", .. launch, .. arguments])
            start.ArgumentList.Add(argument);
        return start;
    }

    /// <summary>The start of an elevated Windows Terminal that runs smgr in a new window of its own.</summary>
    internal static ProcessStartInfo TerminalCommand(string terminal, string folder, IReadOnlyList<string> launch, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(terminal) { UseShellExecute = true, Verb = "runas" };
        foreach (string argument in (IEnumerable<string>)["-w", "new", "new-tab", "-d", folder, "--", .. launch, .. arguments])
            start.ArgumentList.Add(WindowsTerminal.Escape(argument));
        return start;
    }

    /// <summary>The start of an elevated smgr in a window of the console.</summary>
    internal static ProcessStartInfo WindowCommand(string folder, IReadOnlyList<string> launch, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(launch[0]) { UseShellExecute = true, Verb = "runas", WorkingDirectory = folder };
        foreach (string argument in launch.Skip(1).Concat(arguments))
            start.ArgumentList.Add(argument);
        return start;
    }

    private static int RunInThisTerminal(ProcessStartInfo start)
    {
        // Ctrl+C at the password prompt goes to sudo and to this process, which has to stay until sudo has ended.
        ConsoleCancelEventHandler stay = (_, e) => e.Cancel = true;
        Console.CancelKeyPress += stay;
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The process did not start.");
            process.WaitForExit();
            return process.ExitCode;
        }
        finally { Console.CancelKeyPress -= stay; }
    }

    private static void StartOfShell(ProcessStartInfo start)
    {
        // No process is returned when the shell hands the start to one that runs, which is a success too.
        using var process = Process.Start(start);
    }
}
