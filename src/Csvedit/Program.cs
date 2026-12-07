using System.Reflection;
using Csvedit.Core.Document;
using Csvedit.Tui;
using Shared.Core;

namespace Csvedit;

internal static class Program
{
    private static int Main(string[] args) =>
        Run(
            args,
            Console.Out,
            Console.Error,
            recent => CsveditHost.RunPicker(recent, LoadLayouts()),
            (file, recent) => CsveditHost.Run(file, recent, LoadLayouts()),
            LoadRecent,
            (path, loadRecent) => CsveditHost.RunNew(path, loadRecent, LoadLayouts()));

    /// <summary>
    /// Runs the command line. With no arguments, <paramref name="showPicker"/> is given the recent list (null when there is no store) and shows
    /// the picker. With a file, the file is loaded (its layout guessed), recorded in the recent list, and <paramref name="runDocument"/> runs its
    /// grid. A path that does not exist, in a folder that does, runs <paramref name="runNew"/> (the new-file flow); a missing folder is reported.
    /// A file that cannot be opened is reported on <paramref name="stderr"/> and the grid is not run. Returns the process exit code.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the load errors.</param>
    /// <param name="showPicker">Shows the picker over the given recent list.</param>
    /// <param name="runDocument">Runs the grid of a loaded file, with the recent list that Ctrl+O picks from.</param>
    /// <param name="loadRecent">Loads the recent list, or returns null when there is no store.</param>
    /// <param name="runNew">Runs the new-file flow for a path that does not exist, with the recent list's loader.</param>
    internal static int Run(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        Action<RecentFiles?> showPicker,
        Action<OpenedCsv, RecentFiles?> runDocument,
        Func<RecentFiles?> loadRecent,
        Action<string, Func<RecentFiles?>> runNew)
    {
        if (args is ["--version"])
        {
            stdout.WriteLine("csvedit " + Version());
            return 0;
        }

        if (args is [])
        {
            showPicker(loadRecent());
            return 0;
        }

        if (!TryParseArguments(args, out string? path))
        {
            return Usage(stderr);
        }

        string full = Path.GetFullPath(path!);
        if (!File.Exists(full) && !Directory.Exists(full))
        {
            if (Path.GetDirectoryName(full) is not { } folder || !Directory.Exists(folder))
            {
                stderr.WriteLine($"csvedit: {full}: the folder does not exist");
                return 1;
            }

            runNew(full, loadRecent);
            return 0;
        }

        (OpenedCsv? file, string? error) = CsveditHost.TryLoad(path!);
        if (file is null)
        {
            stderr.WriteLine("csvedit: " + error);
            return 1;
        }

        runDocument(file, CsveditHost.RecordRecent(loadRecent, file.Path));
        return 0;
    }

    // The one file argument: non-empty and not an option. Anything else is a usage error.
    private static bool TryParseArguments(string[] args, out string? path)
    {
        path = null;
        if (args is [{ Length: > 0 } arg] && !arg.StartsWith('-'))
        {
            path = arg;
            return true;
        }

        return false;
    }

    // The recent list, or null when there is no store location.
    private static RecentFiles? LoadRecent()
    {
        string? store = RecentFiles.DefaultStorePathFor("csvedit");
        return store is null ? null : RecentFiles.Load(store);
    }

    // The remembered layouts, or null when there is no store location.
    private static LayoutStore? LoadLayouts()
    {
        string? store = LayoutStore.DefaultStorePath();
        return store is null ? null : LayoutStore.Load(store);
    }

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
