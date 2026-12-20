using Cleanup.Core.Categories;
using Cleanup.Core.Config;

namespace Cleanup.Core.Tests;

public class WindowsSetupTests
{
    private static CleanupEnvironment EnvironmentFor(string root) =>
        new(new UnsupportedCleanupPlatform(PlatformKind.Windows, Path.Join(root, "home"), Path.Join(root, "temp")), () => DateTime.UtcNow, null, root, null);

    [Fact]
    public void Defaults_are_conservative()
    {
        var env = EnvironmentFor(Path.GetFullPath("setup-test"));
        foreach (CleanupCategory category in new CleanupCategory[] { new VisualStudioPackagesCategory(), new WindowsInstallerDownloadsCategory() })
        {
            Assert.Equal([PlatformKind.Windows], category.Platforms);
            Assert.True(category.DefaultEnabled);
            Assert.False(category.DefaultSelected);
            Assert.True(category.Rebuildable);
            Assert.Equal(TimeSpan.FromDays(7), category.DefaultIdle);
            Assert.Equal(env.Platform.TempFolder, Assert.Single(category.DefaultFolders(env)));
        }
    }

    [Fact]
    public void Packages_require_recognized_parent_and_setup_file()
    {
        string root = Directory.CreateTempSubdirectory("cleanup-packages-test-").FullName;
        try
        {
            var env = EnvironmentFor(root);
            string temp = Directory.CreateDirectory(env.Platform.TempFolder).FullName;
            string parent = Directory.CreateDirectory(Path.Join(temp, "abc12345")).FullName;
            const string hash = "0123456789ABCDEF0123";
            foreach (string name in new[] { "Microsoft.DiagnosticsHub.One", "Microsoft.DiagnosticsHub.Two", "Microsoft.VisualStudio.One", "Microsoft.VisualStudio.Two" })
                MakePackage(parent, name + "." + hash, "payload.vsix");
            string valid = MakePackage(parent, "Win11SDK_Test." + hash, "WinSdkInstaller.exe");
            File.WriteAllText(Path.Join(valid, "winsdksetup.exe"), "");
            Directory.CreateDirectory(Path.Join(valid, "Installers"));
            string mixed = MakePackage(parent, "Microsoft.Mixed." + hash, "payload.vsix");
            File.WriteAllText(Path.Join(mixed, "notes.txt"), "");
            string wrongExtension = MakePackage(parent, "Microsoft.Other." + hash, "notes.txt");
            string wrongName = MakePackage(parent, "Other.Test." + hash, "setup.exe");
            string wrongParent = Directory.CreateDirectory(Path.Join(temp, "ABC12346")).FullName;
            string bad = MakePackage(wrongParent, "Microsoft.VisualStudio.Test." + hash, "setup.exe");
            var category = new VisualStudioPackagesCategory();
            var found = category.Candidates([temp, root], env).ToArray();
            Assert.Contains(valid, found);
            Assert.DoesNotContain(wrongExtension, found);
            Assert.DoesNotContain(mixed, found);
            Assert.DoesNotContain(wrongName, found);
            Assert.DoesNotContain(bad, found);
            Assert.DoesNotContain(parent, found);
            Directory.Delete(Path.Join(parent, "Microsoft.DiagnosticsHub.Two." + hash), true);
            Assert.False(category.ConditionHolds(valid, env));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Downloads_require_complete_markers_and_exact_locations()
    {
        string root = Directory.CreateTempSubdirectory("cleanup-downloads-test-").FullName;
        try
        {
            var env = EnvironmentFor(root);
            string temp = Directory.CreateDirectory(env.Platform.TempFolder).FullName;
            string setup = Directory.CreateDirectory(Path.Join(temp, "VS", "Setup", Guid.NewGuid().ToString())).FullName;
            string[] names = ["BootstrapperInformation.json", "vs_installer.opc", "vs_setup_bootstrapper.exe"];
            foreach (string name in names) File.WriteAllText(Path.Join(setup, name), "");
            string extra = Path.Join(setup, "other.exe"); File.WriteAllText(extra, "");
            string code = Directory.CreateDirectory(Path.Join(temp, "vscode-stable-system-x64")).FullName;
            string executable = Path.Join(code, "CodeSetup-stable-" + new string('a', 40) + ".exe");
            File.WriteAllText(executable, ""); File.WriteAllText(Path.Join(code, "update-metadata.json"), "");
            string near = Path.Join(code, "CodeSetup-stable-" + new string('a', 39) + ".exe"); File.WriteAllText(near, "");
            var category = new WindowsInstallerDownloadsCategory();
            var found = category.Candidates([temp, root], env).ToArray();
            Assert.Equal(4, found.Length);
            Assert.Contains(executable, found);
            Assert.DoesNotContain(extra, found);
            Assert.DoesNotContain(near, found);
            File.Delete(Path.Join(setup, names[0]));
            Assert.False(category.ConditionHolds(Path.Join(setup, names[1]), env));
            File.Delete(Path.Join(code, "update-metadata.json"));
            Assert.False(category.ConditionHolds(executable, env));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string MakePackage(string parent, string name, string file)
    {
        string folder = Directory.CreateDirectory(Path.Join(parent, name)).FullName;
        File.WriteAllText(Path.Join(folder, file), "");
        return folder;
    }
}
