using System.Reflection;

namespace Csvedit;

internal static class Program
{
    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>
    /// Runs the command line. Until the window exists, a file or no arguments are reported as not implemented. Anything that is not
    /// exactly <c>--version</c>, no arguments, or one file argument is a usage error. Returns the process exit code.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the not-implemented message.</param>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args is ["--version"])
        {
            stdout.WriteLine("csvedit " + Version());
            return 0;
        }

        if (args is [] || TryParseFile(args))
        {
            stderr.WriteLine("csvedit: not implemented yet");
            return 1;
        }

        return Usage(stderr);
    }

    // The one file argument: non-empty and not an option.
    private static bool TryParseFile(string[] args) =>
        args is [{ Length: > 0 } arg] && !arg.StartsWith('-');

    private static int Usage(TextWriter stderr)
    {
        stderr.WriteLine("usage: csvedit <file>");
        stderr.WriteLine("       csvedit               pick a recently used file");
        stderr.WriteLine("       csvedit --version");
        return 2;
    }

    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
