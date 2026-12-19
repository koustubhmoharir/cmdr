using System.Text.Json;

namespace Termex.Lsp;

/// <summary>The UI must get approval before running this specific installation.</summary>
public sealed class MissingServerException(ServerInstall plan) : IOException("Language server is not installed.")
{
    public ServerInstall Plan { get; } = plan;
}

public sealed partial record ServerProfile
{
    private const string Roslyn = "5.13.0-1.26514.10";
    private const string Gopls = "v0.25.0";
    private const string Native = "7.1.2";
    private const string Wrapper = "6.1.0";

    private static string? OnPath(string name)
    {
        try { return FindExecutable(name); }
        catch (FileNotFoundException) { return null; }
    }

    private static string CompiledServer(string family, string name, string? tools)
    {
        if (OnPath(name) is { } installed) return installed;
        if (tools == null) throw new FileNotFoundException($"Cannot find {name} on PATH.");
        bool go = family == "go";
        string directory = Path.Combine(tools, name, go ? Gopls : Roslyn);
        string binary = Path.Combine(directory, OperatingSystem.IsWindows() ? name + ".exe" : name);
        if (File.Exists(binary)) return binary;
        throw new MissingServerException(go
            ? new(directory, FindExecutable("go"), ["install", "golang.org/x/tools/gopls@" + Gopls], GoBin: true)
            : new(directory, FindExecutable("dotnet"), ["tool", "install", name, "--version", Roslyn, "--tool-path", directory]));
    }

    private static (string Executable, string[] Arguments) TypeScript(string directory, string? tools, JsonElement preference)
    {
        // Inspect manifests only. The project CLI runs after the normal workspace trust prompt.
        string? manager = preference.ValueKind == JsonValueKind.Undefined ? null : String(preference, "packageManager");
        string? lockManager = null, localWrapper = null, nativeCli = null;
        bool legacy = false;
        for (string? dir = directory; dir != null; dir = Path.GetDirectoryName(dir))
        {
            string modules = Path.Combine(dir, "node_modules");
            string package = Path.Combine(modules, "typescript");
            if (!legacy && File.Exists(Path.Combine(package, "package.json")))
            {
                if (IsNative(package))
                {
                    nativeCli = Path.Combine(package, "bin", "tsc");
                    if (!File.Exists(nativeCli)) throw new FileNotFoundException($"Missing TypeScript CLI at {nativeCli}. Restore project dependencies.");
                    break;
                }
                legacy = File.Exists(Path.Combine(package, "lib", "tsserver.js"));
            }
            string wrapper = Path.Combine(modules, "typescript-language-server", "lib", "cli.mjs");
            if (localWrapper == null && File.Exists(wrapper)) localWrapper = wrapper;
            string manifest = Path.Combine(dir, "package.json");
            if (manager == null && File.Exists(manifest))
            {
                using var json = JsonDocument.Parse(File.ReadAllText(manifest));
                if (json.RootElement.Field("packageManager") is { ValueKind: JsonValueKind.String } value)
                    manager = value.GetString()!.Split('@')[0];
            }
            if (lockManager == null)
            {
                if (File.Exists(Path.Combine(dir, "pnpm-lock.yaml"))) lockManager = "pnpm";
                else if (File.Exists(Path.Combine(dir, "package-lock.json"))) lockManager = "npm";
                else if (File.Exists(Path.Combine(dir, "yarn.lock"))) lockManager = "yarn";
                else if (File.Exists(Path.Combine(dir, "bun.lock"))) lockManager = "bun";
            }
            if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"))) break;
        }

        if (nativeCli != null) return (FindExecutable("node"), [nativeCli, "--lsp", "--stdio"]);
        if (legacy)
        {
            if (localWrapper != null) return (FindExecutable("node"), [localWrapper, "--stdio"]);
            if (GlobalWrapper() is { } available) return available;
        }
        else if (GlobalNative() is { } native) return native;

        string name = legacy ? "typescript-language-server" : "typescript";
        string version = legacy ? Wrapper : Native;
        if (tools == null) throw new FileNotFoundException($"Install {name}@{version} or configure the TypeScript server.");
        string output = Path.Combine(tools, name, version);
        string entry = Path.Combine(output, "node_modules", name, legacy ? "lib" : "bin", legacy ? "cli.mjs" : "tsc");
        string node = FindExecutable("node");
        if (File.Exists(entry)) return (node, legacy ? [entry, "--stdio"] : [entry, "--lsp", "--stdio"]);

        bool hasPnpm = OnPath("pnpm") != null || (OperatingSystem.IsWindows() && OnPath("pnpm.cmd") != null);
        manager ??= lockManager ?? (hasPnpm ? "pnpm" : "npm");
        if (manager is not ("npm" or "pnpm"))
            throw new ArgumentException($"Automatic installs support pnpm and npm. Set languageServers.typescript.packageManager or install {name} manually.");
        string[] args = [manager == "pnpm" ? "add" : "install", "--ignore-scripts", "--save-exact", $"{name}@{version}"];
        string? executable = OnPath(manager);
        if (executable == null && OperatingSystem.IsWindows() && OnPath(manager + ".cmd") is { } shim)
        {
            // npm and Corepack shims normally invoke these scripts. Never pass a project command to cmd.exe.
            string modules = Path.Combine(Path.GetDirectoryName(shim)!, "node_modules");
            string[] paths = manager == "npm"
                ? [Path.Combine(modules, "npm", "bin", "npm-cli.js")]
                : [Path.Combine(modules, "pnpm", "bin", "pnpm.cjs"), Path.Combine(modules, "corepack", "dist", "pnpm.js")];
            if (paths.FirstOrDefault(File.Exists) is { } script)
            {
                executable = node;
                args = [script, .. args];
            }
        }
        if (executable == null) throw new FileNotFoundException($"Cannot find {manager} on PATH. Install it or set languageServers.typescript.packageManager.");
        throw new MissingServerException(new(output, executable, args, JavaScript: true));
    }

    private static bool IsNative(string package)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(package, "package.json")));
        return json.RootElement.Field("version") is { ValueKind: JsonValueKind.String } version
            && int.TryParse(version.GetString()!.Split('.')[0], out int major) && major >= 7;
    }

    private static (string Executable, string[] Arguments)? GlobalNative()
    {
        string? tsc = OnPath("tsc");
        if (tsc != null)
        {
            string real = File.ResolveLinkTarget(tsc, true)?.FullName ?? tsc;
            string? package = Path.GetDirectoryName(Path.GetDirectoryName(real));
            if (package != null && Path.GetFileName(package) == "typescript"
                && File.Exists(Path.Combine(package, "package.json")) && IsNative(package))
                return (tsc, ["--lsp", "--stdio"]);
        }
        if (OperatingSystem.IsWindows() && OnPath("tsc.cmd") is { } shim)
        {
            var package = Path.Combine(Path.GetDirectoryName(shim)!, "node_modules", "typescript");
            if (File.Exists(Path.Combine(package, "package.json")) && IsNative(package))
                return (FindExecutable("node"), [Path.Combine(package, "bin", "tsc"), "--lsp", "--stdio"]);
        }
        return null;
    }

    private static (string Executable, string[] Arguments)? GlobalWrapper(string? configuredShim = null)
    {
        if (configuredShim == null && OnPath("typescript-language-server") is { } server) return (server, ["--stdio"]);
        if (OperatingSystem.IsWindows() && (configuredShim ?? OnPath("typescript-language-server.cmd")) is { } shim)
        {
            var script = Path.Combine(Path.GetDirectoryName(shim)!, "node_modules", "typescript-language-server", "lib", "cli.mjs");
            if (File.Exists(script)) return (FindExecutable("node"), [script, "--stdio"]);
        }
        return null;
    }
}
