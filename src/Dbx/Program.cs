using System.Reflection;

namespace Dbx;

internal static class Program
{
    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the command line. Returns the process exit code. The user interface is not built yet: with no arguments, or one
    /// path to a config file, dbx reports that and returns 1.
    /// </summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args is ["--version"])
        {
            stdout.WriteLine("dbx " + Version());
            return 0;
        }

        if (args is [] || args is [var configPath] && configPath.Length > 0 && !configPath.StartsWith('-'))
        {
            stderr.WriteLine("dbx: the user interface is not implemented yet");
            return 1;
        }

        return Usage(stderr);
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
