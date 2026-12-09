using System.Reflection;
using Mdedit.Tui;
using Shared.Core;

namespace Mdedit;

internal static class Program
{
    private static int Main(string[] args) =>
        Run(
            args,
            Console.Out,
            Console.Error,
            (recent, mode) => MdeditHost.RunPicker(recent, mode),
            (file, recent, mode) => MdeditHost.Run(file, recent, mode),
            (path, loadRecent, mode) => MdeditHost.RunNew(path, loadRecent, mode),
            LoadRecent);

    /// <summary>
    /// Runs the command line. Without a file, <paramref name="showPicker"/> is given the recent list (null when there is no store) and shows
    /// the picker. With a path that does not exist, <paramref name="runNew"/> runs the new-file flow for it. With a file, the file is loaded,
    /// recorded in the recent list, and <paramref name="runDocument"/> runs its window. A file that does not load is reported on
    /// <paramref name="stderr"/> and the window is not run. Each of the three actions is given the mode that the flags choose (see
    /// <see cref="StartMode"/>). Returns the process exit code.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the load errors.</param>
    /// <param name="showPicker">Shows the picker over the given recent list, for the mode.</param>
    /// <param name="runDocument">Runs the window of a loaded file, with the recent list that Ctrl+O picks from, for the mode.</param>
    /// <param name="runNew">Runs the new-file flow for a path that does not exist, with the loader of the recent list, for the mode.</param>
    /// <param name="loadRecent">Loads the recent list, or returns null when there is no store.</param>
    internal static int Run(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        Action<RecentFiles?, StartMode> showPicker,
        Action<OpenedFile, RecentFiles?, StartMode> runDocument,
        Action<string, Func<RecentFiles?>, StartMode> runNew,
        Func<RecentFiles?> loadRecent)
    {
        if (args is ["--version"])
        {
            stdout.WriteLine("mdedit " + Version());
            return 0;
        }

        if (!TryParseArguments(args, out string? path, out StartMode mode))
        {
            return Usage(stderr);
        }

        if (path is null)
        {
            showPicker(loadRecent(), mode);
            return 0;
        }

        if (MdeditHost.Missing(path))
        {
            runNew(path, loadRecent, mode);
            return 0;
        }

        OpenedFile file;
        try
        {
            file = MdeditHost.Load(path);
        }
        catch (TextFileException ex)
        {
            stderr.WriteLine("mdedit: " + MdeditHost.Describe(ex));
            return 1;
        }

        runDocument(file, MdeditHost.RecordRecent(loadRecent, path), mode);
        return 0;
    }

    // The options and the one file argument. At most one start-mode flag (-e, --edit, -s, --source); any other argument that starts with '-'
    // is an unknown option. At most one file, and it is not empty. Anything else is a usage error. The mode is Read without a flag.
    private static bool TryParseArguments(string[] args, out string? path, out StartMode mode)
    {
        path = null;
        mode = StartMode.Read;
        bool flagged = false;
        var files = new List<string>();
        foreach (string arg in args)
        {
            if (TryModeFlag(arg, out StartMode flag))
            {
                if (flagged)
                {
                    return false;
                }

                mode = flag;
                flagged = true;
            }
            else if (arg.StartsWith('-'))
            {
                return false;
            }
            else
            {
                files.Add(arg);
            }
        }

        if (files is [])
        {
            return true;
        }

        if (files is [{ Length: > 0 } file])
        {
            path = file;
            return true;
        }

        return false;
    }

    // The start-mode flags: -e and --edit open the editable view, -s and --source open the source editor.
    private static bool TryModeFlag(string arg, out StartMode mode)
    {
        switch (arg)
        {
            case "-e" or "--edit":
                mode = StartMode.View;
                return true;
            case "-s" or "--source":
                mode = StartMode.Source;
                return true;
            default:
                mode = StartMode.Read;
                return false;
        }
    }

    // The recent list, or null when there is no store location.
    private static RecentFiles? LoadRecent()
    {
        string? store = RecentFiles.DefaultStorePathFor("mdedit");
        return store is null ? null : RecentFiles.Load(store);
    }

    private static int Usage(TextWriter stderr)
    {
        stderr.WriteLine("usage: mdedit [-e | -s] <file>");
        stderr.WriteLine("       mdedit [-e | -s]      pick a recently used file");
        stderr.WriteLine("       mdedit --version");
        stderr.WriteLine("flags: -e, --edit     open in the editable view");
        stderr.WriteLine("       -s, --source   open in the source editor");
        stderr.WriteLine("       no flag        open in read mode");
        return 2;
    }

    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
