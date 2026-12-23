using Cleanup.Core.Categories;
using Cleanup.Core.Config;

namespace Cleanup.Core.Tests;

public class WindowsCategoryTests
{
    private static CleanupEnvironment EnvironmentFor(string root, string? goCache = null) =>
        new(new UnsupportedCleanupPlatform(PlatformKind.Windows, Path.Join(root, "home"), Path.Join(root, "temp")),
            () => DateTime.UtcNow, goCache, root, null) { LocalAppData = Path.Join(root, "local") };

    [Fact]
    public void Windows_defaults_use_local_app_data_and_temp()
    {
        string root = Path.GetFullPath("windows-category-test");
        CleanupEnvironment environment = EnvironmentFor(root);
        Assert.Equal(Path.Join(root, "local", "go-build"), Assert.Single(new GoBuildCacheCategory().DefaultFolders(environment)));
        Assert.Equal(Path.Join(root, "local", "NuGet", "v3-cache"), Assert.Single(new NugetHttpCacheCategory().DefaultFolders(environment)));
        Assert.Equal(Path.Join(root, "local", "npm-cache"), Assert.Single(new NpmCacheCategory().DefaultFolders(environment)));
        Assert.Equal(Path.Join(root, "temp", ".net"), Assert.Single(new DotnetBundlesCategory().DefaultFolders(environment)));
        Assert.Equal(Path.Join(root, "temp"), Assert.Single(new MSBuildTempCategory().DefaultFolders(environment)));
        Assert.Equal(Path.Join(root, "temp"), Assert.Single(new GoBuildTempCategory().DefaultFolders(environment)));
        Assert.Empty(new TestOutputCategory().DefaultFolders(environment));
        Assert.Empty(new DotnetBuildOutputCategory().DefaultFolders(environment));
        Assert.Equal(Path.Join(root, "custom", "go-build"), Assert.Single(new GoBuildCacheCategory().DefaultFolders(EnvironmentFor(root, Path.Join(root, "custom", "go-build")))));
    }

    [Fact]
    public void Linux_only_categories_stay_off_windows()
    {
        foreach (string id in new[] { "dotnetPipes", "emptyTempFolders", "testRepositories", "vitestCaches", "claudeScratch", "workerLogs" })
        {
            Assert.DoesNotContain(PlatformKind.Windows, CleanupCategories.Find(id)!.Platforms);
        }
    }

    [Fact]
    public void Windows_temp_and_build_patterns_find_only_the_expected_names()
    {
        string root = Directory.CreateTempSubdirectory("cleanup-windows-category-").FullName;
        try
        {
            CleanupEnvironment environment = EnvironmentFor(root);
            string temp = Directory.CreateDirectory(environment.Platform.TempFolder).FullName;
            string msbuild = Directory.CreateDirectory(Path.Join(temp, "MSBuildTempAbc")).FullName;
            string pid = Directory.CreateDirectory(Path.Join(temp, "MSBuild123")).FullName;
            string go = Directory.CreateDirectory(Path.Join(temp, "go-build123")).FullName;
            string near = Directory.CreateDirectory(Path.Join(temp, "go-buildx")).FullName;
            Assert.Contains(msbuild, new MSBuildTempCategory().Candidates([temp], environment));
            Assert.DoesNotContain(pid, new MSBuildTempCategory().Candidates([temp], environment));
            Assert.Contains(go, new GoBuildTempCategory().Candidates([temp], environment));
            Assert.DoesNotContain(near, new GoBuildTempCategory().Candidates([temp], environment));
            string bin = Directory.CreateDirectory(Path.Join(root, "bin")).FullName;
            string debug = Directory.CreateDirectory(Path.Join(bin, "app", "Debug")).FullName;
            Assert.Contains(debug, new DotnetBuildOutputCategory().Candidates([bin], environment));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
