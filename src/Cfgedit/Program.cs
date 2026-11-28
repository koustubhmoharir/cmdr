using System.Reflection;
using Cfgedit.Core;
using Cfgedit.Core.Files;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Cfgedit.Tui;
using Cmdr.Core.Config;
using Logvu.Core.Config;
using Shared.Core;

namespace Cfgedit;

internal static class Program
{
    /// <summary>The application checks of every window and of <c>--check</c>: cmdr's and logvu's own rules for their configuration files.</summary>
    private static readonly IReadOnlyList<IConfigCheck> Checks = [new CmdrConfigCheck(), new LogvuConfigCheck()];

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the command line with the recent-files picker, the main window and the new-file flow. Returns the process exit code.</summary>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr) =>
        Run(
            args,
            stdout,
            stderr,
            recent => CfgeditHost.RunPicker(recent, checks: Checks),
            (file, recent, schema) => CfgeditHost.Run(file, recent, schema, checks: Checks),
            LoadRecent,
            (path, format, loadRecent) => CfgeditHost.RunNew(path, format, loadRecent, checks: Checks));

    /// <summary>
    /// Runs the command line. With no arguments, <paramref name="showPicker"/> is given the recent list (null when there is no store)
    /// and shows the picker. With a file, the file is loaded, recorded in the recent list, and <paramref name="runDocument"/> runs its
    /// window. A file that does not load is reported on <paramref name="stderr"/> and the window is not run. Returns the process exit code.
    /// </summary>
    /// <param name="args">The arguments.</param>
    /// <param name="stdout">Receives the version.</param>
    /// <param name="stderr">Receives the usage and the load errors.</param>
    /// <param name="showPicker">Shows the picker over the given recent list.</param>
    /// <param name="runDocument">
    /// Runs the window of a loaded file, with the recent list that Ctrl+O picks from and the schema options of the command line.
    /// </param>
    /// <param name="loadRecent">Loads the recent list, or returns null when there is no store.</param>
    /// <param name="runNew">
    /// Runs the new-file flow for a path that does not exist, with the format named on the command line (or null) and the recent list
    /// loader. Null uses <see cref="CfgeditHost.RunNew"/>.
    /// </param>
    /// <param name="loadSettings">The settings that <c>--check</c> validates with. Null reads the user's settings file.</param>
    internal static int Run(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        Action<RecentFiles?> showPicker,
        Action<OpenedFile, RecentFiles?, SchemaOptions> runDocument,
        Func<RecentFiles?> loadRecent,
        Action<string, IConfigFormat?, Func<RecentFiles?>>? runNew = null,
        Func<CfgeditSettings>? loadSettings = null,
        Func<SchemaCache?>? loadCache = null)
    {
        if (args is ["--version"])
        {
            stdout.WriteLine("cfgedit " + Version());
            return 0;
        }

        if (args is [])
        {
            showPicker(loadRecent());
            return 0;
        }

        if (!TryParseArguments(args, out string? path, out string? formatName, out bool check, out SchemaOptions? schema))
        {
            return Usage(stderr);
        }

        IConfigFormat? format = null;
        if (formatName is not null)
        {
            format = Formats.FromName(formatName);
            if (format is null)
            {
                stderr.WriteLine($"cfgedit: unknown format '{formatName}'; use xml, json, jsonc, json5, env, toml or yaml");
                return 2;
            }
        }

        if (check)
        {
            return Check(path!, format, schema!, loadSettings ?? (() => CfgeditSettings.LoadDefault()), loadCache ?? SchemaSession.DefaultCache, stderr);
        }

        // A path that does not exist starts the new-file flow, which asks inside the application whether to create it.
        if (!File.Exists(path!) && !Directory.Exists(path!))
        {
            try
            {
                (runNew ?? ((newPath, newFormat, recentLoader) => CfgeditHost.RunNew(newPath, newFormat, recentLoader, checks: Checks)))(path!, format, loadRecent);
            }
            catch (CfgeditException ex)
            {
                stderr.WriteLine("cfgedit: " + CfgeditHost.Describe(ex));
                return 1;
            }

            return 0;
        }

        OpenedFile file;
        try
        {
            file = CfgeditHost.Load(path!, format);
        }
        catch (CfgeditException ex)
        {
            stderr.WriteLine("cfgedit: " + CfgeditHost.Describe(ex));
            return 1;
        }

        runDocument(file, CfgeditHost.RecordRecent(loadRecent, path!), schema!);
        return 0;
    }

    /// <summary>
    /// The check of <c>--check</c>: loads the file as opening does, without the window. A file that does not load, or whose text does not parse,
    /// prints its error as <c>path:line:col: message</c> (or without the position) and returns 1. A parsed file is validated against its schema
    /// unless <c>--no-schema</c> is given (the application checks of <see cref="Checks"/> are part of the diagnostics): each diagnostic prints <c>path:line:col: error: message</c> or <c>…: warning: message</c>, in document
    /// order; a failed schema prints <c>path: error: schema uri: message</c>; an unavailable one and the settings or reference problems print
    /// <c>path: warning: …</c>. Returns 1 for an error diagnostic or a failed schema, else 0. Success prints nothing.
    /// </summary>
    private static int Check(string path, IConfigFormat? format, SchemaOptions schema, Func<CfgeditSettings> loadSettings, Func<SchemaCache?> loadCache, TextWriter stderr)
    {
        ConfigDocument? document;
        try
        {
            DocumentFile file = CfgeditHost.Load(path, format).File;
            if (file.ParseError is { } parseError)
            {
                stderr.WriteLine(CfgeditHost.Describe(parseError));
                return 1;
            }

            document = file.Document;
        }
        catch (CfgeditException ex)
        {
            stderr.WriteLine(CfgeditHost.Describe(ex));
            return 1;
        }

        if (document is null || schema.NoSchema)
        {
            return 0;
        }

        // Cache only: --check never fetches. A remote schema that is not in the cache is reported as not checked.
        var session = new SchemaSession(schema, loadSettings(), SchemaSession.DefaultSources(loadCache()), Checks);
        SchemaValidation validation = session.Update(path, document);
        int code = 0;
        foreach (string problem in session.Problems)
        {
            stderr.WriteLine($"{path}: warning: {problem}");
        }

        if (session.State == DocumentSchemaState.Failed)
        {
            stderr.WriteLine($"{path}: error: schema {session.SchemaUri?.AbsoluteUri}: {session.SchemaMessage}");
            code = 1;
        }
        else if (validation.Failure is { } failure)
        {
            // A limit fails this document's check only; the schema itself stays usable.
            stderr.WriteLine($"{path}: error: schema {session.SchemaUri?.AbsoluteUri}: {failure.Message}");
            code = 1;
        }
        else if (session.State == DocumentSchemaState.Unavailable)
        {
            stderr.WriteLine($"{path}: warning: schema {session.SchemaUri?.AbsoluteUri} not checked: {session.SchemaMessage} (open the file in cfgedit to fetch it)");
        }

        foreach (SchemaWarning warning in validation.Warnings)
        {
            string position = warning.Line is int line ? $":{line}:{warning.Column ?? 1}" : string.Empty;
            stderr.WriteLine($"{path}: warning: schema {warning.Location.AbsoluteUri}{position}: {warning.Message}");
        }

        foreach (SchemaDiagnostic diagnostic in validation.Diagnostics)
        {
            (int line, int column) = SchemaValidation.PositionOf(document, diagnostic);
            bool error = diagnostic.Severity == SchemaSeverity.Error;
            stderr.WriteLine($"{path}:{line}:{column}: {(error ? "error" : "warning")}: {diagnostic.Message}");
            if (error)
            {
                code = 1;
            }
        }

        return code;
    }

    // The file, the --format option, the --check flag and the schema options, in any order. An option needs its value, and --check, --schema and
    // --no-schema may each appear once; --schema and --no-schema exclude each other. Anything else that starts with '-', an empty argument, a second
    // file and a missing file are usage errors.
    private static bool TryParseArguments(string[] args, out string? path, out string? format, out bool check, out SchemaOptions? schema)
    {
        path = null;
        format = null;
        check = false;
        string? schemaReference = null;
        bool noSchema = false;
        schema = null;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--check" && !check)
            {
                check = true;
            }
            else if (arg == "--format")
            {
                if (i + 1 >= args.Length)
                {
                    return false;
                }

                format = args[++i];
            }
            else if (arg == "--schema" && schemaReference is null && !noSchema)
            {
                if (i + 1 >= args.Length || args[i + 1].Length == 0)
                {
                    return false;
                }

                schemaReference = args[++i];
            }
            else if (arg == "--no-schema" && !noSchema && schemaReference is null)
            {
                noSchema = true;
            }
            else if (arg.Length > 0 && !arg.StartsWith('-') && path is null)
            {
                path = arg;
            }
            else
            {
                return false;
            }
        }

        schema = new SchemaOptions(schemaReference, noSchema);
        return path is not null;
    }

    // The recent list, or null when there is no store location.
    private static RecentFiles? LoadRecent()
    {
        string? store = RecentFiles.DefaultStorePathFor("cfgedit");
        return store is null ? null : RecentFiles.Load(store);
    }

    private static int Usage(TextWriter stderr)
    {
        stderr.WriteLine("usage: cfgedit <file> [--format xml|json|jsonc|json5|env|toml|yaml]");
        stderr.WriteLine("       cfgedit <file> [--schema <path|uri> | --no-schema]");
        stderr.WriteLine("       cfgedit <file> --check [--format xml|json|jsonc|json5|env|toml|yaml] [--schema <path|uri> | --no-schema]");
        stderr.WriteLine("       cfgedit               pick a recently used file");
        stderr.WriteLine("       cfgedit --version");
        return 2;
    }

    private static string Version() =>
        typeof(Program).Assembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), inherit: false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
}
