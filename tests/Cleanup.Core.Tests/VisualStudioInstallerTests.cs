using Cleanup.Core.Categories;
using Cleanup.Core.Config;

namespace Cleanup.Core.Tests;

public class VisualStudioInstallerTests
{
    private static readonly string[] Markers = ["setup.exe", "vs_installer.exe", "vs_installer.version.json", "VSInstallerElevationService.exe", "vswhere.exe"];

    [Fact]
    public void Defaults_describe_windows_installer_extractions()
    {
        string root = Path.GetFullPath("vs-test");
        CleanupEnvironment environment = EnvironmentFor(root);
        var category = new VisualStudioInstallerCategory();
        Assert.Equal("visualStudioInstaller", category.Id);
        Assert.Equal([PlatformKind.Windows], category.Platforms);
        Assert.True(category.DefaultEnabled);
        Assert.False(category.DefaultSelected);
        Assert.True(category.Rebuildable);
        Assert.Equal(TimeSpan.FromDays(3), category.DefaultIdle);
        Assert.Equal(environment.Platform.TempFolder, Assert.Single(category.DefaultFolders(environment)));
    }

    [Fact]
    public void Finds_only_complete_named_folders_immediately_in_temp()
    {
        string root = Directory.CreateTempSubdirectory("cleanup-vs-test-").FullName;
        try
        {
            CleanupEnvironment environment = EnvironmentFor(root);
            string temp = Directory.CreateDirectory(environment.Platform.TempFolder).FullName;
            string valid = MakeInstaller(temp, "abc12345.xyz");
            foreach (string name in new[] { "Abc12346.xyz", "abc1234.xyz", "abc123456.xyz", "abc12345.xy", "abc12345.xyz0", "abc12345-xyz" })
                MakeInstaller(temp, name);
            string missing = MakeInstaller(temp, "12345678.abc");
            File.Delete(Path.Join(missing, "vswhere.exe"));
            string other = Directory.CreateDirectory(Path.Join(root, "other")).FullName;
            string wrongParent = MakeInstaller(other, "abcdefgh.123");
            var category = new VisualStudioInstallerCategory();
            Assert.Equal([valid], category.Candidates([temp, other], environment));
            Assert.False(category.ConditionHolds(wrongParent, environment));
            Assert.False(category.ConditionHolds(missing, environment));
            Directory.Delete(Path.Join(valid, "resources"));
            Assert.False(category.ConditionHolds(valid, environment));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static CleanupEnvironment EnvironmentFor(string root) =>
        new(new UnsupportedCleanupPlatform(PlatformKind.Windows, Path.Join(root, "home"), Path.Join(root, "temp")),
            () => DateTime.UtcNow, null, root, null);

    private static string MakeInstaller(string parent, string name)
    {
        string folder = Directory.CreateDirectory(Path.Join(parent, name)).FullName;
        foreach (string marker in Markers)
            File.WriteAllText(Path.Join(folder, marker), "");
        Directory.CreateDirectory(Path.Join(folder, "resources"));
        return folder;
    }
}
