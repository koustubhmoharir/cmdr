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
        UnpackedLibraries.GiveToUser();
        return Run(args, Console.Out, Console.Error);
    }

    internal static int Run(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the command line and the user interface. Returns the process exit code.</summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr) => Run(args, stdout, stderr, RunUserInterface);

    /// <summary>Runs the command line. Returns the process exit code.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the errors.</param>
    /// <param name="runUserInterface">
    /// Runs the user interface with a tab shown, opened with what its arguments gave, or null for its default. A test seam.
    /// </param>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Action<FixedTab, string?> runUserInterface)
    {
        // An elevated copy has no user interface, so it is answered before anything else.
        if (args is [ServiceElevation.Flag, ..]) return ServiceElevation.Execute(args);
        if (args is [ProcessElevation.Flag, ..]) return ProcessElevation.Execute(args);

        if (args is ["--version"])
        {
            stdout.WriteLine("smgr " + Version());
            return 0;
        }

        // Options of the whole application go before the name of the tab, and are read here. There are none yet.
        string[] rest = args;

        // What follows is the name of a tab, and the arguments that the tab reads itself. Without a name the first tab is shown.
        FixedTab? tab = rest.Length == 0 ? FixedTab.All[0] : FixedTab.All.FirstOrDefault(t => t.Command == rest[0]);
        TabArguments? arguments = tab?.Parse(rest.Length == 0 ? [] : rest[1..]);
        if (tab == null || arguments == null)
        {
            stderr.WriteLine("usage: smgr");
            foreach (FixedTab listed in FixedTab.All) stderr.WriteLine($"       smgr {listed.Command} {listed.Usage}".TrimEnd());
            stderr.WriteLine("       smgr --version");
            return 2;
        }

        if (arguments.Error != null)
        {
            stderr.WriteLine("smgr: " + arguments.Error);
            return 1;
        }

        runUserInterface(tab, arguments.Value);
        return 0;
    }

    private static void RunUserInterface(FixedTab tab, string? argument)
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
    }

    // The version set in Directory.Build.props.
    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
