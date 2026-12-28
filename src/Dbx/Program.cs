using System.Reflection;
using Dbx.Core.Config;
using Dbx.Tui;
using Shared.Core;

namespace Dbx;

internal static class Program
{
    private static int Main(string[] args)
    {
        UnpackedLibraries.GiveToUser();
        return Run(args, Console.Out, Console.Error);
    }

    /// <summary>Runs the command line and the user interface. Returns the process exit code.</summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr) => Run(args, stdout, stderr, DbxHost.Run);

    /// <summary>
    /// Runs the command line. With no arguments, dbx opens the default configuration file; with one path, that file. A file that does not load
    /// is reported on <paramref name="stderr"/> and the user interface is not started. Otherwise <paramref name="runUserInterface"/> runs the
    /// user interface for the loaded configuration. Returns the process exit code.
    /// </summary>
    /// <param name="args">The command line arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the errors.</param>
    /// <param name="runUserInterface">Runs the user interface for a configuration. A test seam.</param>
    /// <param name="defaultPath">The default configuration file's path, or null when there is none. Null for <see cref="DbxConfigFile.DefaultPath"/>.</param>
    internal static int Run(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        Action<DbxConfig> runUserInterface,
        Func<string?>? defaultPath = null)
    {
        if (args is ["--version"])
        {
            stdout.WriteLine("dbx " + Version());
            return 0;
        }

        if (args is [])
        {
            return Open(defaultPath is null ? DbxConfigFile.DefaultPath() : defaultPath(), stderr, runUserInterface);
        }

        if (args is [var configPath] && configPath.Length > 0 && !configPath.StartsWith('-'))
        {
            return Open(configPath, stderr, runUserInterface);
        }

        return Usage(stderr);
    }

    // Loads the configuration at the path and runs the user interface for it. A path that is missing, or a file that does not load, is reported
    // with the way to fix it, and the user interface is not started.
    private static int Open(string? path, TextWriter stderr, Action<DbxConfig> runUserInterface)
    {
        if (path is null)
        {
            stderr.WriteLine("dbx: no folder for the default configuration file; give a path");
            return 1;
        }

        DbxConfig config;
        try
        {
            config = DbxConfigFile.Load(path);
        }
        catch (DbxConfigException ex)
        {
            stderr.WriteLine($"dbx: {ex.Message}");
            stderr.WriteLine($"dbx: edit it with: termex {path}");
            return 1;
        }

        runUserInterface(config);
        return 0;
    }

    private static int Usage(TextWriter stderr)
    {
        stderr.WriteLine("usage: dbx [config.json]");
        stderr.WriteLine("       dbx --version");
        return 2;
    }

    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
