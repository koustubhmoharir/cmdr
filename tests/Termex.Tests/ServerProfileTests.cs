using System.Text.Json;
using Termex.Lsp;

namespace Termex.Tests;

public sealed class ServerProfileTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "termex-profile-" + Guid.NewGuid().ToString("N"));
    public ServerProfileTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);
    private string Config(string language, object? extra = null)
    {
        var executable = Path.Combine(dir, "server"); File.WriteAllText(executable, "");
        var config = Path.Combine(dir, "settings.json");
        File.WriteAllText(config, JsonSerializer.Serialize(new { languageServers = new Dictionary<string, object> { [language] = extra ?? new { executable } } }));
        return config;
    }
    [Theory]
    [InlineData("a.cs", "csharp", "csharp")]
    [InlineData("a.go", "go", "go")]
    [InlineData("a.ts", "typescript", "typescript")]
    [InlineData("a.mts", "typescript", "typescript")]
    [InlineData("a.cts", "typescript", "typescript")]
    [InlineData("a.tsx", "typescript", "typescriptreact")]
    public void Resolves_languages(string file, string key, string id)
    {
        var profile = ServerProfile.Resolve(Path.Combine(dir, file), Config(key));
        Assert.Equal(id, profile!.LanguageId); Assert.Equal(dir, profile.Root); Assert.NotNull(profile.Warning);
    }
    [Fact]
    public void Disabled_and_unsupported_are_not_resolved()
    {
        Assert.Null(ServerProfile.Resolve(Path.Combine(dir, "a.cs"), Config("csharp", new { enabled = false })));
        Assert.Null(ServerProfile.Resolve(Path.Combine(dir, "a.txt"), null));
    }
    [Fact]
    public void Ambiguous_solutions_use_project_directory()
    {
        var project = Path.Combine(dir, "project"); Directory.CreateDirectory(project);
        File.WriteAllText(Path.Combine(project, "test.csproj"), "");
        File.WriteAllText(Path.Combine(dir, "a.sln"), "Project(\"{id}\") = \"test\", \"project/test.csproj\", \"{id}\"");
        File.WriteAllText(Path.Combine(dir, "b.slnx"), "<Solution><Project Path=\"project/test.csproj\" /></Solution>");
        var profile = ServerProfile.Resolve(Path.Combine(project, "test.cs"), Config("csharp"));
        Assert.Equal(project, profile!.Root); Assert.Contains("Multiple solutions", profile.Warning);
    }
    [Fact]
    public void Go_workspace_covering_module_is_selected()
    {
        var module = Path.Combine(dir, "module"); Directory.CreateDirectory(module);
        File.WriteAllText(Path.Combine(module, "go.mod"), "module test");
        File.WriteAllText(Path.Combine(dir, "go.work"), "use (\n ./module\n)\n");
        Assert.Equal(dir, ServerProfile.Resolve(Path.Combine(module, "a.go"), Config("go"))!.Root);
    }
    [Fact]
    public void Active_parent_solution_reuses_only_compatible_listed_projects_without_overriding_explicit_roots()
    {
        var nested = Path.Combine(dir, "nested");
        var sibling = Path.Combine(dir, "sibling");
        Directory.CreateDirectory(nested); Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Combine(nested, ".git"), "gitdir: elsewhere");
        File.WriteAllText(Path.Combine(nested, "nested.csproj"), "");
        File.WriteAllText(Path.Combine(nested, "nested.slnx"), "<Solution><Project Path=\"nested.csproj\" /></Solution>");
        File.WriteAllText(Path.Combine(sibling, "sibling.csproj"), "");
        File.WriteAllText(Path.Combine(dir, "parent.slnx"), "<Solution><Project Path=\"nested/nested.csproj\" /></Solution>");
        var config = Config("csharp");
        var parent = ServerProfile.Resolve(Path.Combine(dir, "parent.cs"), config, dir)!;
        var file = Path.Combine(nested, "file.cs");

        Assert.Equal(nested, ServerProfile.Resolve(file, config)!.Root);
        Assert.Equal(dir, ServerProfile.Resolve(file, config, activeProfiles: [parent])!.Root);
        Assert.Equal(sibling, ServerProfile.Resolve(Path.Combine(sibling, "file.cs"), config, activeProfiles: [parent])!.Root);
        Assert.Equal(nested, ServerProfile.Resolve(file, config, nested, [parent])!.Root);
        Assert.Equal(nested, ServerProfile.Resolve(file, config, activeProfiles: [parent with { Arguments = ["different"] }])!.Root);
        var exact = ServerProfile.Resolve(file, config)!;
        Assert.Equal(nested, ServerProfile.Resolve(file, config, activeProfiles: [parent, exact])!.Root);
        var configured = Config("csharp", new { executable = parent.Executable, root = nested });
        Assert.Equal(nested, ServerProfile.Resolve(file, configured, activeProfiles: [parent])!.Root);
    }
    [Fact]
    public void Most_specific_folder_override_replaces_base_values()
    {
        var child = Path.Combine(dir, "child");
        Directory.CreateDirectory(child);
        var executable = Path.Combine(dir, "server");
        File.WriteAllText(executable, "");
        var config = Config("go", new
        {
            enabled = false,
            executable,
            folders = new Dictionary<string, object>
            {
                [child] = new { enabled = true, root = dir, arguments = new[] { "custom" } }
            }
        });
        var profile = ServerProfile.Resolve(Path.Combine(child, "a.go"), config);
        Assert.NotNull(profile);
        Assert.Equal(dir, profile.Root);
        Assert.Equal(new[] { "custom" }, profile.Arguments);
    }
}
