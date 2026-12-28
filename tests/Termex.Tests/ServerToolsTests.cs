using System.Diagnostics;
using Termex.Lsp;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Termex.Tests;

[CollectionDefinition("Server tools PATH", DisableParallelization = true)]
public class ServerToolsPathCollection { }

[Collection("Server tools PATH")]
public class ServerToolsTests
{
    private sealed class Scope : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "termex-tools-" + Guid.NewGuid());
        private readonly string? oldPath = Environment.GetEnvironmentVariable("PATH");
        public string Bin => Path.Combine(Root, "bin");
        public string Settings => Path.Combine(Root, "settings.json");
        public string Source => Path.Combine(Root, "project", "a.ts");
        public Scope()
        {
            Directory.CreateDirectory(Bin);
            Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
            Directory.CreateDirectory(Path.Combine(Root, "project", ".git"));
            Environment.SetEnvironmentVariable("PATH", Bin);
            File.WriteAllText(Settings, "{}");
            File.WriteAllText(Source, "");
        }
        public string Put(string relative, string text = "")
        {
            string path = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }
        public string Command(string name, string content = "#!/bin/sh\nexit 0\n")
        {
            string path = Put(Path.Combine("bin", OperatingSystem.IsWindows() ? name + ".exe" : name), content);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return path;
        }
        public ServerProfile? Resolve() => ServerProfile.Resolve(Source, Settings);
        public void Dispose()
        {
            Environment.SetEnvironmentVariable("PATH", oldPath);
            Directory.Delete(Root, true);
        }
    }

    [Fact]
    public void NativeProjectUsesNodeAndLocalCli()
    {
        using var s = new Scope();
        string node = s.Command("node");
        s.Put("project/node_modules/typescript/package.json", "{\"version\":\"7.1.2\"}");
        string cli = s.Put("project/node_modules/typescript/bin/tsc");
        var profile = s.Resolve()!;
        Assert.Equal(node, profile.Executable);
        Assert.Equal(new[] { cli, "--lsp", "--stdio" }, profile.Arguments);
    }

    [Theory]
    [InlineData("5.9.0")]
    [InlineData("6.0.0")]
    public void LegacyProjectUsesWorkspaceWrapper(string version)
    {
        using var s = new Scope();
        string node = s.Command("node");
        s.Put("project/node_modules/typescript/package.json", $$"""{"version":"{{version}}"}""");
        s.Put("project/node_modules/typescript/lib/tsserver.js");
        string cli = s.Put("project/node_modules/typescript-language-server/lib/cli.mjs");
        var profile = s.Resolve()!;
        Assert.Equal(node, profile.Executable);
        Assert.Equal(new[] { cli, "--stdio" }, profile.Arguments);
    }

    [Theory]
    [InlineData("{\"packageManager\":\"npm@10\"}", "{}", "npm")]
    [InlineData("{}", "{}", "pnpm")]
    [InlineData("{\"packageManager\":\"npm@10\"}", "{\"languageServers\":{\"typescript\":{\"packageManager\":\"pnpm\"}}}", "pnpm")]
    public void InstallPlanSelectsManagerWithoutWriting(string manifest, string settings, string manager)
    {
        using var s = new Scope();
        s.Command("node");
        s.Command("npm");
        s.Command("pnpm");
        s.Put("project/package.json", manifest);
        s.Put("project/pnpm-lock.yaml");
        File.WriteAllText(s.Settings, settings);
        var plan = Assert.Throws<MissingServerException>(() => s.Resolve()).Plan;
        Assert.Equal(Path.Combine(s.Bin, OperatingSystem.IsWindows() ? manager + ".exe" : manager), plan.Executable);
        Assert.Contains("typescript@7.1.2", plan.Arguments);
        Assert.False(Directory.Exists(plan.DirectoryPath));
    }

    [Fact]
    public void ManagedFallbackAndConfigurationFailures()
    {
        using var s = new Scope();
        string node = s.Command("node");
        string entry = s.Put("tools/typescript/7.1.2/node_modules/typescript/bin/tsc");
        Assert.Equal(new[] { entry, "--lsp", "--stdio" }, s.Resolve()!.Arguments);
        Assert.Equal(node, s.Resolve()!.Executable);
        File.WriteAllText(s.Settings, "{\"languageServers\":{\"typescript\":{\"enabled\":false}}}");
        Assert.Null(s.Resolve());
        File.WriteAllText(s.Settings, "{\"languageServers\":{\"typescript\":{\"executable\":\"missing-custom\"}}}");
        Assert.Throws<FileNotFoundException>(() => s.Resolve());
        File.WriteAllText(s.Settings, "{}");
        File.Delete(entry);
        s.Put("project/package.json", "{\"packageManager\":\"yarn@4\"}");
        Assert.Throws<ArgumentException>(() => s.Resolve());
    }

    [Fact]
    public async Task InstallCancellationAndFailureAreReported()
    {
        if (OperatingSystem.IsWindows()) return;
        using var s = new Scope();
        string executable = s.Command("fake", "#!/bin/sh\necho failed >&2\nexit 7\n");
        string directory = Path.Combine(s.Root, "install");
        var install = new ServerInstall(directory, executable, [], JavaScript: true);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => install.RunAsync(cancelled.Token));
        Assert.False(Directory.Exists(directory));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => install.RunAsync(CancellationToken.None));
        Assert.Contains("exit code 7", error.Message);
        Assert.Contains("failed", error.Message);
        Assert.True(File.Exists(Path.Combine(directory, "package.json")));
    }
    [Fact]
    public void ToolsFolderOfTheUserReplacesTheOneBesideTheSettings()
    {
        using var s = new Scope();
        s.Command("node");
        string beside = s.Put("tools/typescript/7.1.2/node_modules/typescript/bin/tsc");
        string own = s.Put("own/typescript/7.1.2/node_modules/typescript/bin/tsc");
        Assert.Equal(beside, s.Resolve()!.Arguments[0]);
        Assert.Equal(own, ServerProfile.Resolve(s.Source, s.Settings, toolsFolder: Path.Combine(s.Root, "own"))!.Arguments[0]);
    }

    [Fact]
    public async Task InstallByRootRunsAsTheUserOfTheFolder()
    {
        // Runs only as root with a folder of somebody else, so an ordinary test run returns here.
        if (!OperatingSystem.IsLinux() || !Environment.IsPrivilegedProcess || Environment.GetEnvironmentVariable("SUDO_UID") is not { } uid) return;
        using var s = new Scope();
        string executable = s.Command("fake", "#!/bin/sh\n/usr/bin/id -u > ran\necho \"$HOME\" > home\n/bin/mkdir -p sub && /bin/touch sub/file\n");
        Process.Start("/bin/chown", ["-R", uid, s.Root])!.WaitForExit();
        File.SetUnixFileMode(s.Root, (UnixFileMode)0x1ED);
        var install = new ServerInstall(Path.Combine(s.Root, "a", "b", "install"), executable, [], JavaScript: true);

        var user = LanguageController.UserOf(install);
        Assert.NotNull(user);
        await install.RunAsync(CancellationToken.None, user);

        Assert.Equal(uid, File.ReadAllText(Path.Combine(install.DirectoryPath, "ran")).Trim());
        Assert.Equal(user.Home, File.ReadAllText(Path.Combine(install.DirectoryPath, "home")).Trim());
        using var find = Process.Start(new ProcessStartInfo("/usr/bin/find", [Path.Combine(s.Root, "a"), "-uid", "0"]) { RedirectStandardOutput = true })!;
        Assert.Equal("", await find.StandardOutput.ReadToEndAsync());
    }

    [Fact]
    public async Task InstallForAUserPreparesTheFolderBeforeItIsGivenAway()
    {
        if (OperatingSystem.IsWindows()) return;
        using var s = new Scope();
        string directory = Path.Combine(s.Root, "install");
        var steps = new List<string>();
        var user = new InstallUser(Environment.UserName, s.Root,
            folder => { steps.Add("make"); Directory.CreateDirectory(folder); },
            folder => steps.Add(File.Exists(Path.Combine(folder, "package.json")) ? "give" : "give too early"));
        string executable = s.Command("fake");

        // Only root may start a program as another user, so elsewhere the start is refused, after the folder was prepared.
        try { await new ServerInstall(directory, executable, [], JavaScript: true).RunAsync(CancellationToken.None, user); }
        catch (System.ComponentModel.Win32Exception) { }

        Assert.Equal(["make", "give"], steps);
    }

    [Theory]
    [InlineData("go", "go", "gopls", "v0.25.0")]
    [InlineData("cs", "dotnet", "roslyn-language-server", "5.13.0-1.26514.10")]
    public void CompiledServerProducesInstallPlan(string extension, string tool, string server, string version)
    {
        using var s = new Scope();
        string executable = s.Command(tool);
        string file = s.Put("project/main." + extension);
        var plan = Assert.Throws<MissingServerException>(() => ServerProfile.Resolve(file, s.Settings)).Plan;
        Assert.Equal(executable, plan.Executable);
        Assert.Equal(Path.Combine(s.Root, "tools", server, version), plan.DirectoryPath);
        Assert.Equal(extension == "go", plan.GoBin);
        Assert.Contains(plan.Arguments, argument => argument.Contains(version));
        Assert.False(Directory.Exists(plan.DirectoryPath));
    }

    [Fact]
    public void InstallationRequiresApprovalAndSeparateTrust()
    {
        if (OperatingSystem.IsWindows()) return;
        // Root installs as the user, who cannot run or write what this test makes. InstallByRootRunsAsTheUserOfTheFolder covers that.
        if (Environment.IsPrivilegedProcess) return;
        using var s = new Scope();
        string marker = Path.Combine(s.Root, "installed");
        s.Command("go", "#!/bin/sh\n/bin/touch '" + marker + "'\n/bin/touch \"$GOBIN/gopls\"\n/bin/chmod +x \"$GOBIN/gopls\"\n");
        string file = s.Put("project/main.go");
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(80, 25);
        using var workspace = new Workspace(app, [new TextEditorFactory()], s.Root, RecentFiles.Load(Path.Combine(s.Root, "recent.json")));
        UiScenario.Run(app, workspace, Steps);

        IEnumerable<bool> Steps()
        {
            Assert.True(workspace.Open(file));
            var session = Assert.IsType<TextEditorSession>(workspace.Active);
            var view = Assert.IsType<TextEditorView>(session.View);
            yield return true;
            app.Keyboard.RaiseKeyDownEvent(Key.F12);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Install prompt")) yield return tick;
            Assert.False(File.Exists(marker));
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog == null, "Cancelled install")) yield return tick;
            Assert.False(File.Exists(marker));
            app.Keyboard.RaiseKeyDownEvent(Key.F12);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Second install prompt")) yield return tick;
            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            foreach (bool tick in UiScenario.Until(() => File.Exists(marker), "Installer execution")) yield return tick;
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog != null, "Trust prompt")) yield return tick;
            Assert.True(File.Exists(Path.Combine(s.Root, "tools", "gopls", "v0.25.0", "gopls")));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(view)?.TopDialog == null, "Declined trust")) yield return tick;
            Assert.True(session.Code?.Server?.Running != true);
        }
    }

}
