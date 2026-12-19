using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Termex.Lsp;

public sealed record ServerProfile(string LanguageId, string Root, string Executable, string[] Arguments, JsonElement Settings, string? Warning)
{
    public static bool Supports(string path) => Language(path) is not null;
    public string Family => LanguageId == "typescriptreact" ? "typescript" : LanguageId;

    private static string? Language(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cs" => "csharp",
        ".go" => "go",
        ".ts" or ".mts" or ".cts" => "typescript",
        ".tsx" => "typescriptreact",
        _ => null
    };

    public static ServerProfile? Resolve(string path, string? settingsPath, string? rootOverride = null)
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
        string root = rootOverride ?? configuredRoot ?? FindRoot(directory, key, out warning);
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
        if (OperatingSystem.IsWindows() && key == "typescript" &&
            Path.GetFileNameWithoutExtension(exe).Equals("typescript-language-server", StringComparison.OrdinalIgnoreCase)
            && (exe == "typescript-language-server" || exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Path.IsPathFullyQualified(exe) && exe.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
                throw new ArgumentException("Executable must be absolute or a bare command name.");
            var command = Path.IsPathFullyQualified(exe)
                ? exe
                : FindShim(exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe);
            var script = Path.Combine(Path.GetDirectoryName(command)!, "node_modules", "typescript-language-server", "lib", "cli.mjs");
            if (!File.Exists(script)) throw new FileNotFoundException($"Cannot find npm language server entry point: {script}");
            exe = FindExecutable("node");
            args = [script, .. args];
        }
        else if (OperatingSystem.IsWindows() && exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Specify the executable and its arguments directly instead of a command script.");
        else exe = FindExecutable(exe);
        var settings = Pick("settings");
        if (settings.ValueKind == JsonValueKind.Undefined) settings = JsonSerializer.SerializeToElement(new { });
        else if (settings.ValueKind != JsonValueKind.Object) throw new ArgumentException("settings must be an object.");
        return new(language, root, exe, args, settings.Clone(), warning);
    }
    private static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static string String(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new ArgumentException($"{name} must be a nonempty string.");

    private static string[] ReadArguments(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(x => String(x, "argument")).ToArray()
            : throw new ArgumentException("arguments must be an array.");

    private static string FindShim(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            if (Path.IsPathFullyQualified(dir) && File.Exists(Path.Combine(dir, name + ".cmd"))) return Path.Combine(dir, name + ".cmd");
        throw new FileNotFoundException($"Language server npm shim not found: {name}");
    }
    private static string FindExecutable(string name)
    {
        if (Path.IsPathFullyQualified(name)) return File.Exists(name) ? name : throw new FileNotFoundException($"Language server executable not found: {name}");
        if (name.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0) throw new ArgumentException("Executable must be absolute or a bare command name.");
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(dir)) continue;
            foreach (var suffix in OperatingSystem.IsWindows() ? new[] { ".exe", "" } : new[] { "" })
            { var file = Path.Combine(dir, name + suffix); if (File.Exists(file)) return file; }
        }
        throw new FileNotFoundException($"Language server executable not found on trusted PATH: {name}");
    }
    private static string FindRoot(string directory, string key, out string? warning)
    {
        warning = null;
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
            var projectDir = ancestors.FirstOrDefault(d => Directory.GetFiles(d, "*.csproj").Length > 0);
            if (projectDir is not null)
            {
                var projects = Directory.GetFiles(projectDir, "*.csproj");
                foreach (var d in ancestors)
                {
                    var solutions = Directory.GetFiles(d, "*.sln").Concat(Directory.GetFiles(d, "*.slnx")).ToArray();
                    var matches = solutions.Where(s => SolutionIncludes(s, projects)).ToArray();
                    if (matches.Length == 0) continue;
                    if (solutions.Length > 1)
                    {
                        warning = "Multiple solutions are present; using the project directory.";
                        return projectDir;
                    }
                    var vs = Path.Combine(d, ".vscode", "settings.json");
                    if (File.Exists(vs) && File.ReadAllText(vs).Contains("dotnet.defaultSolution"))
                        warning = "VS Code dotnet.defaultSolution is configured; check it before launch.";
                    return d;
                }
                return projectDir;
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
