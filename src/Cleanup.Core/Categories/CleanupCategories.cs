namespace Cleanup.Core.Categories;

/// <summary>
/// The categories in the order of the design. When an item belongs to two categories, or lies inside another item, it is listed once, in
/// the first category of this order.
/// </summary>
public static class CleanupCategories
{
    /// <summary>Every category the cleanup knows, on every system. A category that does not exist on the running system is not scanned.</summary>
    public static IReadOnlyList<CleanupCategory> All { get; } =
    [
        new WindowsSwapCategory(),
        new SqlServerLogsCategory(),
        new VisualStudioInstallerCategory(),
        new VisualStudioPackagesCategory(),
        new WindowsInstallerDownloadsCategory(),
        new WindowsDiagnosticLogsCategory(),
        new GoBuildCacheCategory(),
        new GoBuildTempCategory(),
        new MSBuildTempCategory(),
        new DotnetPipesCategory(),
        new VitestCachesCategory(),
        new TestRepositoriesCategory(),
        new EmptyTempFoldersCategory(),
        new DotnetBundlesCategory(),
        new TestOutputCategory(),
        new DotnetBuildOutputCategory(),
        new NugetHttpCacheCategory(),
        new NpmCacheCategory(),
        new ClaudeScratchCategory(),
        new WorkerLogsCategory(),
    ];

    /// <summary>The category with the id, or null when there is none.</summary>
    public static CleanupCategory? Find(string id) => All.FirstOrDefault(category => category.Id == id);
}
