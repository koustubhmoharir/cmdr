using System.Collections.Frozen;

namespace Processes.Core;

/// <summary>Names a process by what it runs rather than by its host, and tells the processes that only start others.</summary>
public static class ProcessNames
{
    private static readonly FrozenSet<string> Shells =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "sh", "bash", "dash", "zsh", "ksh", "fish", "ash", "pwsh", "powershell", "cmd");

    private static readonly FrozenSet<string> Hosts =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "node", "bun", "deno", "python", "ruby", "perl", "php", "dotnet", "java");

    private static readonly FrozenSet<string> Launchers = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "systemd", "init", "podman-init", "docker-init", "tini", "dumb-init", "catatonit", "conmon", "sshd", "login", "su", "sudo", "doas",
        "runuser", "cron", "crond", "tmux", "zellij", "screen", "dbus-daemon", "gnome-shell", "plasmashell", "gnome-session-binary",
        "kitty", "konsole", "alacritty", "foot", "wezterm-gui", "xterm", "gnome-terminal-server", "ptyxis", "xdg-desktop-portal",
        "WindowsTerminal", "wt", "OpenConsole", "conhost");

    // What Windows starts its services and the programs of the user with.
    private static readonly FrozenSet<string> WindowsStarters = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "explorer", "services", "svchost", "wininit", "winlogon", "userinit", "sihost", "smss", "taskhostw", "System");

    // Without -File and -f: what follows them is the script.
    private static readonly string[] PowerShellValueOptions =
    [
        "-ExecutionPolicy", "-ex", "-ep", "-WindowStyle", "-w", "-Version", "-OutputFormat", "-InputFormat", "-ConfigurationName",
        "-WorkingDirectory", "-wd", "-SettingsFile",
    ];

    // The folders inside a package that say nothing about it.
    private static readonly FrozenSet<string> CommonFolders =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "lib", "dist", "bin", "build", "out", "src");

    // The options that take their value as the next argument.
    private static readonly FrozenDictionary<string, string[]> ValueOptions = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["pwsh"] = PowerShellValueOptions,
        ["powershell"] = PowerShellValueOptions,
        ["node"] = ["-r", "--require", "--import", "--loader", "--experimental-loader", "-C", "--conditions"],
        ["python"] = ["-W", "-X"],
        ["java"] = ["-cp", "-classpath", "--class-path", "-p", "--module-path", "--add-modules"],
        ["php"] = ["-d", "-c"],
        ["perl"] = ["-I"],
        ["ruby"] = ["-I"],
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // The script names that say nothing without their folder.
    private static readonly FrozenSet<string> PlainScripts =
        FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "index.js", "main.js", "cli.js", "bin.js", "__main__.py", "index.mjs");

    private enum Kind { Nothing, Script, Code }

    /// <summary>What is running, on one line: the program, and for a host or a shell what it runs.</summary>
    public static string Title(ProcessInfo info)
    {
        if (info.Exited)
            return OneLine(info.Name + " (exited)");

        var arguments = info.Arguments;
        bool windows = IsWindows(info);
        string program = ProgramName(info, windows);

        // A program that writes its own title over its arguments.
        if (arguments is [var only] && Rewritten(only) is { } prefix
            && (prefix.Equals(program, StringComparison.Ordinal) || prefix.Equals(info.Name, StringComparison.Ordinal)))
            return OneLine(WithService(only, info, program));

        string host = WithoutVersion(program);
        string title = program;
        if (arguments is not null && (Shells.Contains(host) || Hosts.Contains(host)))
        {
            var (_, what) = Run(host, arguments, windows);
            if (what is not null)
                title = program + " " + what;
        }

        return OneLine(Shells.Contains(host) ? title : WithService(title, info, program));
    }

    /// <summary>
    /// A process of Windows that starts the programs of the user or the services. What it started has nothing else to do with it.
    /// </summary>
    public static bool StartsAllOfWindows(ProcessInfo info)
    {
        // The name is all there is when the rest is withheld, as for services.exe. System has no file.
        bool windows = IsWindows(info) || info.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        return (windows || info.Key is { System: "", Pid: 4 }) && WindowsStarters.Contains(ProgramName(info, windows));
    }

    /// <summary>A process that starts other programs without being an app itself.</summary>
    internal static bool IsLauncher(ProcessInfo info)
    {
        if (info.Key.Pid == 1 || StartsAllOfWindows(info))
            return true;

        bool windows = IsWindows(info);
        string program = ProgramName(info, windows);
        if (Launchers.Contains(program) || program.StartsWith("containerd-shim", StringComparison.OrdinalIgnoreCase))
            return true;

        string host = WithoutVersion(program);
        return Shells.Contains(host) && (info.Arguments is null || Run(host, info.Arguments, windows).Kind == Kind.Nothing);
    }

    private static string WithService(string title, ProcessInfo info, string program) =>
        info.Service is not { Length: > 0 } service
        || title.Contains(service, StringComparison.OrdinalIgnoreCase)
        || service.Contains(program, StringComparison.OrdinalIgnoreCase)
            ? title
            : title + " · " + service;

    private static string OneLine(string text)
    {
        foreach (char c in text)
        {
            if (char.IsControl(c))
                return string.Create(text.Length, text, static (span, source) =>
                {
                    for (int i = 0; i < span.Length; i++)
                        span[i] = char.IsControl(source[i]) ? ' ' : source[i];
                });
        }

        return text;
    }

    private static bool LooksWindows(string? path) =>
        path is not null && (path.StartsWith('\\') || (path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'));

    private static bool IsWindows(ProcessInfo info) =>
        LooksWindows(info.Program) || LooksWindows(info.Arguments is [var first, ..] ? first : null);

    private static string FileName(string path, bool windows)
    {
        int end = windows ? path.LastIndexOfAny(['/', '\\']) : path.LastIndexOf('/');
        return path[(end + 1)..];
    }

    // The text before the first ": " of a rewritten title, or null.
    private static string? Rewritten(string argument)
    {
        int colon = argument.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 ? argument[..colon] : null;
    }

    private static string ProgramName(ProcessInfo info, bool windows)
    {
        string name = "";
        if (info.Program is { } program)
        {
            name = FileName(program, windows);
            if (info.Arguments is [var called, ..] && FileName(called.TrimStart('-'), windows) is { Length: > 0 } own && IsBetter(own, name))
                name = own;
        }
        else if (info.Arguments is [var first, ..])
        {
            // The file name of "sshd: joe@pts/0" would be "0", and the program of another user's process is withheld.
            if (info.Arguments.Count == 1 && Rewritten(first) is { } prefix && prefix == info.Name)
                return info.Name;
            name = FileName(first.StartsWith('-') ? first[1..] : first, windows);
        }

        if (name.Length == 0)
            name = info.Name;

        bool exe = windows || (info.Key.System.Length == 0 && OperatingSystem.IsWindows());
        return exe && name.Length > 4 && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    // The name the program was started by says more than its file, when the file is named by a version alone (.../versions/2.1.0), is
    // the same program with a version (python3 is a link to python3.12), or is one file that is many programs.
    private static bool IsBetter(string called, string file)
    {
        if (called.AsSpan().ContainsAny(" :"))
            return false;
        string plain = WithoutVersion(file);
        return plain is "" or "v" || plain.Equals(WithoutVersion(called), StringComparison.OrdinalIgnoreCase)
            || file is "busybox" or "toybox" or "coreutils" || (file == "dash" && called == "sh");
    }

    private static string WithoutVersion(string program)
    {
        int end = program.Length;
        while (end > 0 && (char.IsAsciiDigit(program[end - 1]) || program[end - 1] == '.'))
            end--;
        return program[..end];
    }

    // What a host or a shell runs, as the text that follows its name in the title.
    private static (Kind Kind, string? Text) Run(string host, IReadOnlyList<string> arguments, bool windows)
    {
        if (Is(host, "cmd"))
            return CmdCommand(arguments, windows);

        bool shell = Shells.Contains(host);
        bool powerShell = host.Equals("pwsh", StringComparison.OrdinalIgnoreCase) || host.Equals("powershell", StringComparison.OrdinalIgnoreCase);
        string[] valued = ValueOptions.GetValueOrDefault(host, []);
        bool runVerb = Is(host, "deno") || Is(host, "bun");
        bool options = true;

        for (int i = 1; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (options && argument == "--")
            {
                options = false;
                continue;
            }

            if (options && argument.Length > 1 && argument[0] == '-')
            {
                if (shell)
                {
                    bool command = powerShell
                        ? Is(argument, "-c") || Is(argument, "-command")
                        : IsCombinedCommand(argument);
                    if (command)
                        return (Kind.Code, CommandText(arguments, i + 1, windows));
                }
                else if (Is(host, "python") && argument.StartsWith("-m", StringComparison.Ordinal))
                {
                    string? module = argument.Length > 2 ? argument[2..] : i + 1 < arguments.Count ? arguments[i + 1] : null;
                    return (Kind.Script, module is null ? "-m" : "-m " + module);
                }
                else if (Is(host, "java") && argument == "-jar")
                {
                    return i + 1 < arguments.Count ? (Kind.Script, FileName(arguments[i + 1], windows)) : (Kind.Nothing, null);
                }
                else if (CodeFlag(host, argument) is { } flag)
                {
                    return (Kind.Code, flag);
                }

                if (valued.Contains(argument, powerShell ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
                    i++;
                continue;
            }

            if (argument == "-" || argument.Length == 0)
                break;

            if (runVerb && argument == "run")
            {
                runVerb = false;
                options = true;
                continue;
            }

            if (Is(host, "dotnet"))
                return (Kind.Script, DotnetText(arguments, i, windows));

            if (Is(host, "java") && !argument.EndsWith(".java", StringComparison.OrdinalIgnoreCase))
                return (Kind.Script, argument[(argument.LastIndexOf('.') + 1)..]);

            return (Kind.Script, ScriptName(argument, windows));
        }

        return (Kind.Nothing, null);
    }

    // cmd /d /s /c "npm run dev", also as /cnpm. With /k it stays open afterwards, but the command is what it was started for.
    private static (Kind Kind, string? Text) CmdCommand(IReadOnlyList<string> arguments, bool windows)
    {
        for (int i = 1; i < arguments.Count && arguments[i].StartsWith('/'); i++)
        {
            if (arguments[i].Length < 2 || char.ToLowerInvariant(arguments[i][1]) is not ('c' or 'k'))
                continue;

            string text = (arguments[i][2..] + " " + string.Join(' ', arguments.Skip(i + 1))).Trim().TrimStart('"');
            string first = text.Split([' ', '\t', '"'], 2)[0];
            return first.Length == 0 ? (Kind.Nothing, null) : (Kind.Code, arguments[i][..2] + " " + FileName(first, windows));
        }

        return (Kind.Nothing, null);
    }

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    // -c, also with other letters as in -lc.
    private static bool IsCombinedCommand(string argument)
    {
        if (argument.Length < 2 || argument[0] != '-')
            return false;

        bool command = false;
        foreach (char c in argument.AsSpan(1))
        {
            if (!char.IsAsciiLetter(c))
                return false;
            command |= c == 'c';
        }

        return command;
    }

    private static string? CodeFlag(string host, string argument)
    {
        if (Is(host, "python"))
            return argument == "-c" ? "-c" : null;
        if (Is(host, "ruby") || Is(host, "perl"))
            return argument == "-e" ? "-e" : null;
        if (!Is(host, "node") && !Is(host, "bun") && !Is(host, "deno"))
            return null;

        return argument switch
        {
            "-e" or "--eval" => "-e",
            "-p" or "--print" => "-p",
            _ => null,
        };
    }

    private static string CommandText(IReadOnlyList<string> arguments, int from, bool windows)
    {
        for (int i = from; i < arguments.Count; i++)
        {
            if (arguments[i].StartsWith('-'))
                continue;

            var text = arguments[i].AsSpan().TrimStart();
            int end = 0;
            while (end < text.Length && !char.IsWhiteSpace(text[end]))
                end++;
            return end == 0 ? "-c" : "-c " + FileName(text[..end].ToString(), windows);
        }

        return "-c";
    }

    private static string DotnetText(IReadOnlyList<string> arguments, int at, bool windows)
    {
        string first = arguments[at];
        if (first == "exec")
        {
            for (int i = at + 1; i < arguments.Count; i++)
            {
                if (arguments[i].EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    return FileName(arguments[i], windows);
            }
        }

        return first.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? FileName(first, windows) : first;
    }

    private static string ScriptName(string path, bool windows)
    {
        string trimmed = windows ? path.TrimEnd('/', '\\') : path.TrimEnd('/');
        string name = FileName(trimmed, windows);
        if (name.Length == 0)
            return path;
        if (!PlainScripts.Contains(name) || trimmed.Length == name.Length)
            return name;

        string above = trimmed[..^(name.Length + 1)];
        string[] folders = windows ? above.Split('/', '\\') : above.Split('/');
        string? folder = PackageFolder(folders);
        return string.IsNullOrEmpty(folder) ? name : folder + "/" + name;
    }

    // The package in the last node_modules, else the nearest folder that says something; or null.
    private static string? PackageFolder(string[] folders)
    {
        int modules = Array.LastIndexOf(folders, "node_modules");
        if (modules >= 0)
        {
            int package = modules + 1;
            if (package + 1 < folders.Length && folders[package].StartsWith('@'))
                package++;
            return package < folders.Length ? folders[package] : null;
        }

        for (int i = folders.Length - 1; i >= 0; i--)
        {
            string folder = folders[i];

            // What is above "..", and above a drive, is not known from the path.
            if (folder == ".." || folder.EndsWith(':'))
                return null;
            if (folder is not ("" or ".") && !CommonFolders.Contains(folder))
                return folder;
        }

        return null;
    }
}
