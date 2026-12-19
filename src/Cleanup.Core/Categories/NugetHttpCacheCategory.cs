using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The NuGet download cache: each file below <c>~/.local/share/NuGet/http-cache</c>. Installed packages stay where they are.</summary>
public sealed class NugetHttpCacheCategory : CleanupCategory
{
    public override string Id => "nugetHttpCache";

    public override string Title => "NuGet download cache";

    public override string Why => "NuGet downloads again what a restore needs; the installed packages are not in this cache.";

    public override string Cost => "The next restore downloads the packages again.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(1);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [environment.Platform.Kind == PlatformKind.Windows ? Path.Join(environment.LocalAppData, "NuGet", "v3-cache") : Path.Join(environment.Platform.HomeFolder, ".local", "share", "NuGet", "http-cache")];

    internal override bool AcceptsFolder(string folder) => CategoryHelpers.NameOf(folder) is "http-cache" or "v3-cache";

    internal override string ExpectedFolder => "a folder named http-cache or v3-cache";

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(CategoryHelpers.FilesBelow);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) => CategoryHelpers.IsFile(path);
}
