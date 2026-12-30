using System.Reflection;
using System.Runtime.CompilerServices;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;

namespace Smgr;

internal static class Program
{
    private static int Main(string[] args)
    {
        // Before anything reads a folder.
        UseHomeOf(FolderUser.BySudo(), home => Environment.SetEnvironmentVariable("HOME", home));
        UnpackedLibraries.GiveToUser();
        return Run(args, Console.Out, Console.Error);
    }

    internal static int Run(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the command line and the user interface. Returns the process exit code.</summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr) =>
        Run(args, stdout, stderr, RunUserInterface, AdminStart.ForThisSystem());

    /// <summary>
    /// Under sudo the settings, the configs and ~ are those of the user who ran it, whatever sudo made of HOME.
    /// </summary>
    /// <param name="sudoUser">The user who ran sudo, or null when this process is not root by sudo of another user.</param>
    /// <param name="setHome">Sets HOME of this process.</param>
    internal static void UseHomeOf(FolderUser? sudoUser, Action<string> setHome)
    {
        if (sudoUser is { Home: { } home } && Path.IsPathFullyQualified(home)) setHome(home);
    }

    /// <summary>Runs the command line. Returns the process exit code.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the errors.</param>
    /// <param name="runUserInterface">
    /// Runs the user interface with a tab shown, opened with what its arguments gave, or null for its default. It returns what to run
    /// with sudo once it has ended, or null. A test seam.
    /// </param>
    /// <param name="admin">Starts smgr with the rights of an administrator.</param>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Func<FixedTab, string?, AdminTarget?> runUserInterface,
        AdminStart admin)
    {
        // An elevated copy has no user interface, so it is answered before anything else.
        if (args is [ServiceElevation.Flag, ..]) return ServiceElevation.Execute(args);
        if (args is [ProcessElevation.Flag, ..]) return ProcessElevation.Execute(args);

        if (args is ["--version"])
        {
            stdout.WriteLine("smgr " + Version());
            return 0;
        }

        // Options of the whole application go before the name of the tab, and are read here.
        bool asAdministrator = args is [AdminStart.Option, ..];
        string[] rest = asAdministrator ? args[1..] : args;

        // What follows is the name of a tab, and the arguments that the tab reads itself. Without a name the first tab is shown.
        FixedTab? tab = rest.Length == 0 ? FixedTab.All[0] : FixedTab.All.FirstOrDefault(t => t.Command == rest[0]);
        TabArguments? arguments = tab?.Parse(rest.Length == 0 ? [] : rest[1..]);
        if (tab == null || arguments == null)
        {
            stderr.WriteLine($"usage: smgr [{AdminStart.Option}]");
            foreach (FixedTab listed in FixedTab.All)
                stderr.WriteLine($"       smgr [{AdminStart.Option}] {listed.Command} {listed.Usage}".TrimEnd());
            stderr.WriteLine("       smgr --version");
            return 2;
        }

        if (arguments.Error != null)
        {
            stderr.WriteLine("smgr: " + arguments.Error);
            return 1;
        }

        // The command line is good, so only now are the rights asked for.
        if (asAdministrator && !admin.Elevated)
            return admin.Run(new(rest.Length == 0 ? null : tab, arguments.Value), stderr);

        // The interface has given the terminal back when it returns.
        return runUserInterface(tab, arguments.Value) is { } restart ? admin.RunWithSudo(restart, stderr) : 0;
    }

    private static AdminTarget? RunUserInterface(FixedTab tab, string? argument)
    {
        // The width measure is installed before any text is laid out.
        RuntimeHelpers.RunModuleConstructor(typeof(DisplayWidthSetup).Module.ModuleHandle);
        using IApplication app = Application.Create();
        app.Init();
        AppLook.Apply();
        using var window = new SmgrWindow(app, SmgrSettings.DefaultPath());
        app.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            window.Open(tab, argument);
            return false;
        });
        app.Run(window);
        return window.RestartWithSudo;
    }

    // The version set in Directory.Build.props.
    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
