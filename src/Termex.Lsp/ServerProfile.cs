using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Termex.Lsp;

public sealed partial record ServerProfile(string LanguageId, string Root, string Executable, string[] Arguments, JsonElement Settings, string? Warning)
{
    public string? ProjectPath { get; init; }
    public string? Solution { get; init; }
    public string[] Solutions { get; init; } = [];
    internal bool ExplicitRoslyn { get; init; }
    public ServerProfile SelectSolution(string fullPath) => this with { Root = Path.GetDirectoryName(Path.GetFullPath(fullPath))!, Solution = Path.GetFullPath(fullPath) };
    public static bool Supports(string path) => Language(path) is not null;
    public bool AutoLoadsCSharpProjects => LanguageId == "csharp" && Arguments.Contains("--autoLoadProjects");
    public string Family => LanguageId == "typescriptreact" ? "typescript" : LanguageId;

    private static string? Language(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "csharp",
        ".go" => "go",
        ".ts" or ".mts" or ".cts" => "typescript",
        ".tsx" => "typescriptreact",
        _ => null
    };

    public static ServerProfile? Resolve(string path, string? settingsPath, string? rootOverride = null, IEnumerable<ServerProfile>? activeProfiles = null, string? toolsFolder = null)
    {
        var language = Language(path);
        if (language is null) return null;
        path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(path)!;
        string key = language == "typescriptreact" ? "typescript" : language;
        JsonElement config = default, folder = default;
        if (settingsPath is not null && File.Exists(settingsPath))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Settings must be an object.");
            if (doc.RootElement.TryGetProperty("languageServers", out var servers))
            {
                if (servers.ValueKind != JsonValueKind.Object) throw new ArgumentException("languageServers must be an object.");
                if (servers.TryGetProperty(key, out var value)) config = value.Clone();
            }
        }
        if (config.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object)) throw new ArgumentException($"languageServers.{key} must be an object.");
        var folders = config.Field("folders");
        if (folders.ValueKind != JsonValueKind.Undefined)
        {
            if (folders.ValueKind != JsonValueKind.Object) throw new ArgumentException("folders must be an object.");
            int longest = -1;
            foreach (var entry in folders.EnumerateObject())
            {
                if (!Path.IsPathFullyQualified(entry.Name) || entry.Value.ValueKind != JsonValueKind.Object) throw new ArgumentException("Folder overrides require absolute paths and object values.");
                var candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(entry.Name));
                var prefix = Path.EndsInDirectorySeparator(candidate) ? candidate : candidate + Path.DirectorySeparatorChar;
                if (candidate.Length <= longest || !(directory.Equals(candidate, Comparison) || directory.StartsWith(prefix, Comparison))) continue;
                folder = entry.Value;
                longest = candidate.Length;
            }
        }
        JsonElement Pick(string name)
        {
            var value = folder.Field(name);
            return value.ValueKind == JsonValueKind.Undefined ? config.Field(name) : value;
        }

        var enabled = Pick("enabled");
        if (enabled.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False)) throw new ArgumentException("enabled must be a boolean.");
        if (enabled.ValueKind == JsonValueKind.False) return null;
        string? warning = null;
        var overrideValue = Pick("root");
        string? configuredRoot = overrideValue.ValueKind == JsonValueKind.Undefined ? null : String(overrideValue, "root");
        string[] projects = [];
        string root = rootOverride ?? configuredRoot ?? FindRoot(directory, key, out warning, out projects);
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("Root must be an absolute path.");
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Language server root does not exist: {root}");
        string exe = Pick("executable").ValueKind == JsonValueKind.Undefined ? key switch
        {
            "csharp" => "roslyn-language-server",
            "go" => "gopls",
            _ => "typescript-language-server"
        } : String(Pick("executable"), "executable");
        string[] args = Pick("arguments").ValueKind == JsonValueKind.Undefined ? key switch
        {
            "csharp" => ["--stdio", "--autoLoadProjects", "--telemetryLevel", "off"],
            "typescript" => ["--stdio"],
            _ => []
        } : ReadArguments(Pick("arguments"));
        // Explicit commands always take precedence. Never offer to replace a missing custom command.
        if (Pick("executable").ValueKind == JsonValueKind.Undefined && Pick("arguments").ValueKind == JsonValueKind.Undefined)
        {
            var tools = toolsFolder ?? (settingsPath == null ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!, "tools"));
            if (key == "typescript")
                (exe, args) = TypeScript(directory, tools, Pick("packageManager"));
            else exe = CompiledServer(key, exe, tools);
        }
        else if (OperatingSystem.IsWindows() && key == "typescript" && (exe == "typescript-language-server" ||
            Path.GetFileName(exe).Equals("typescript-language-server.cmd", StringComparison.OrdinalIgnoreCase)))
        {
            var wrapper = GlobalWrapper(exe == "typescript-language-server" ? null : FindExecutable(exe))
                ?? throw new FileNotFoundException("Cannot find typescript-language-server.");
            exe = wrapper.Executable;
            args = [.. wrapper.Arguments.SkipLast(1), .. args];
        }
        else if (OperatingSystem.IsWindows() && exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Specify the executable and its arguments directly instead of a command script.");
        else exe = FindExecutable(exe);
        var settings = Pick("settings");
        if (settings.ValueKind == JsonValueKind.Undefined) settings = JsonSerializer.SerializeToElement(new { });
        else if (settings.ValueKind != JsonValueKind.Object) throw new ArgumentException("settings must be an object.");
        var profile = new ServerProfile(language, root, exe, args, settings.Clone(), warning);
        if (projects.Length == 0) return profile;

        var active = activeProfiles?.ToArray() ?? [];
        string[] solutions = FindSolutions(directory, projects, active);
        bool explicitRoslyn = solutions.Length > 0 && Pick("arguments").ValueKind == JsonValueKind.Undefined
            && Path.GetFileNameWithoutExtension(exe).Equals("roslyn-language-server", Comparison);
        profile = profile with
        {
            ProjectPath = projects.Length == 1 ? projects[0] : null,
            Solutions = solutions,
            ExplicitRoslyn = explicitRoslyn,
            Arguments = explicitRoslyn ? args.Where(a => a != "--autoLoadProjects").ToArray() : args
        };
        if (solutions.Length == 0) return profile;

        var matches = active.Where(p => profile.CompatibleWith(p) && p.Solution != null
            && solutions.Any(s => s.Equals(p.Solution, Comparison))).ToArray();
        return profile.SelectSolution(matches.Length == 1 ? matches[0].Solution! : solutions[0]);
    }

    // Nested repositories can participate in an enclosing solution. Include an already
    // open parent beyond the boundary only when it explicitly lists this project.
    private static string[] FindSolutions(string directory, string[] projects, ServerProfile[] active)
    {
        var ancestors = new List<string>();
        for (string? d = directory; d != null; d = Directory.GetParent(d)?.FullName) ancestors.Add(d);
        int last = ancestors.FindLastIndex(d => Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git")));
        if (last < 0) last = ancestors.Count - 1;
        var solutions = new List<string>();
        for (int i = ancestors.Count - 1; i >= 0; i--)
        {
            string dir = ancestors[i];
            try
            {
                var candidates = i > last
                    ? active.Where(p => p.Solution != null && p.Root.Equals(dir, Comparison)).Select(p => p.Solution!).Distinct()
                    : Directory.GetFiles(dir, "*.sln").Concat(Directory.GetFiles(dir, "*.slnx"));
                foreach (string path in candidates.Order(StringComparer.Ordinal))
                {
                    try { if (SolutionIncludes(path, projects)) solutions.Add(path); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
                    { /* An unreadable or malformed sibling must not hide other solutions. */ }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return solutions.ToArray();
    }

    public bool CompatibleWith(ServerProfile other) => Family == other.Family && Executable == other.Executable &&
        Arguments.SequenceEqual(other.Arguments) && Settings.GetRawText() == other.Settings.GetRawText();
    private static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static string String(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new ArgumentException($"{name} must be a nonempty string.");

    private static string[] ReadArguments(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(x => String(x, "argument")).ToArray()
            : throw new ArgumentException("arguments must be an array.");

    private static string FindExecutable(string name)
    {
        if (Path.IsPathFullyQualified(name)) return File.Exists(name) ? name : throw new FileNotFoundException($"Language server executable not found: {name}");
        if (name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0) throw new ArgumentException("Executable must be absolute or a bare command name.");
        // A Windows npm installation often includes an extensionless POSIX shell
        // script beside the .cmd shim. It cannot be launched by CreateProcess.
        if (OperatingSystem.IsWindows() && !Path.HasExtension(name)) name += ".exe";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(dir)) continue;
            string file = Path.Combine(dir, name);
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException($"Language server executable not found on trusted PATH: {name}");
    }
    private static string FindRoot(string directory, string key, out string? warning, out string[] nearestProjects)
    {
        warning = null;
        nearestProjects = [];
        var ancestors = new List<string>();
        for (string? d = directory; d is not null; d = Directory.GetParent(d)?.FullName)
        {
            ancestors.Add(d);
            if (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git"))) break;
        }

        if (key == "typescript")
        {
            foreach (var marker in new[] { "tsconfig.json", "package.json" })
                foreach (var d in ancestors)
                    if (File.Exists(Path.Combine(d, marker))) return d;
        }

        if (key == "go")
        {
            var module = ancestors.FirstOrDefault(d => File.Exists(Path.Combine(d, "go.mod")));
            if (module is not null)
            {
                foreach (var d in ancestors)
                {
                    var work = Path.Combine(d, "go.work");
                    if (File.Exists(work) && WorkspaceIncludes(work, module)) return d;
                }
                return module;
            }
        }

        if (key == "csharp")
        {
            foreach (string dir in ancestors)
            {
                nearestProjects = Directory.GetFiles(dir, "*.csproj");
                if (nearestProjects.Length > 0) return dir;
            }
        }
        warning = "No project configuration found; language server has limited project context.";
        return directory;
    }

    private static bool WorkspaceIncludes(string work, string module)
    {
        bool inUseBlock = false;
        foreach (var line in File.ReadLines(work))
        {
            var text = line.Trim();
            if (text.StartsWith("use (", StringComparison.Ordinal))
            {
                inUseBlock = true;
                continue;
            }
            if (inUseBlock && text.StartsWith(")", StringComparison.Ordinal))
            {
                inUseBlock = false;
                continue;
            }
            if (text.StartsWith("use ", StringComparison.Ordinal)) text = text[4..].Trim();
            else if (!inUseBlock) continue;
            if (text.StartsWith("//", StringComparison.Ordinal)) continue;
            var match = Regex.Match(text, "^(?:\"([^\"]+)\"|([^\\s]+))");
            if (!match.Success) continue;
            var path = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            if (Path.GetFullPath(Path.Combine(Path.GetDirectoryName(work)!, path)).Equals(module, Comparison)) return true;
        }
        return false;
    }

    private static bool SolutionIncludes(string solution, string[] projects)
    {
        var text = File.ReadAllText(solution);
        IEnumerable<string> paths;
        if (Path.GetExtension(solution).Equals(".slnx", StringComparison.OrdinalIgnoreCase))
        {
            paths = XDocument.Parse(text).Descendants("Project")
                .Select(e => (string?)e.Attribute("Path")).OfType<string>();
        }
        else
        {
            paths = Regex.Matches(text, "(?m)^Project\\([^\\r\\n]*?=\\s*\"[^\"]*\"\\s*,\\s*\"([^\"]+\\.csproj)\"")
                .Select(m => m.Groups[1].Value);
        }
        var baseDir = Path.GetDirectoryName(solution)!;
        return paths.Any(p => projects.Any(project =>
            Path.GetFullPath(Path.Combine(baseDir, p.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)))
                .Equals(project, Comparison)));
    }
}
