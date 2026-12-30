using System.Reflection;
using System.Runtime.CompilerServices;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;

namespace Smgr;

/// <summary>The tab that smgr starts with.</summary>
internal enum SmgrTab { Processes, Services }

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
    /// <param name="stderr">Receives the usage.</param>
    /// <param name="runUserInterface">Runs the user interface with a tab shown. A test seam.</param>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Action<SmgrTab> runUserInterface)
    {
        // An elevated copy has no user interface, so it is answered before anything else.
        if (args is [ServiceElevation.Flag, ..]) return ServiceElevation.Execute(args);
        if (args is [ProcessElevation.Flag, ..]) return ProcessElevation.Execute(args);

        if (args is ["--version"])
        {
            stdout.WriteLine("smgr " + Version());
            return 0;
        }

        SmgrTab? tab = args switch
        {
            [] or ["processes"] => SmgrTab.Processes,
            ["services"] => SmgrTab.Services,
            _ => null,
        };
        if (tab is not { } shown)
        {
            stderr.WriteLine("usage: smgr [processes|services]");
            stderr.WriteLine("       smgr --version");
            return 2;
        }

        runUserInterface(shown);
        return 0;
    }

    private static void RunUserInterface(SmgrTab tab)
    {
        // The width measure is installed before any text is laid out.
        RuntimeHelpers.RunModuleConstructor(typeof(DisplayWidthSetup).Module.ModuleHandle);
        using IApplication app = Application.Create();
        app.Init();
        AppLook.Apply();
        using var window = new SmgrWindow(app, SmgrSettings.DefaultPath());
        app.AddTimeout(TimeSpan.FromMilliseconds(1), () =>
        {
            if (tab == SmgrTab.Services) window.OpenServices();
            else window.OpenProcesses();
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
