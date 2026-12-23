using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The copies that single-file .NET apps unpack under the home folder, one per app and version: <c>~/.net/&lt;app&gt;/&lt;version&gt;</c>.</summary>
public sealed class DotnetBundlesCategory : CleanupCategory
{
    public override string Id => "dotnetBundles";

    public override string Title => ".NET unpacked apps";

    public override string Why => "A single-file .NET app unpacks its copy again when it runs, so an old copy is not needed.";

    public override string Cost => "The app unpacks again the next time it starts.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(3);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [Path.Join(environment.Platform.Kind == PlatformKind.Windows ? environment.Platform.TempFolder : environment.Platform.HomeFolder, ".net")];

    internal override bool AcceptsFolder(string folder) => CategoryHelpers.NameOf(folder) == ".net";

    internal override string ExpectedFolder => "a folder named .net";

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(CategoryHelpers.Folders).SelectMany(CategoryHelpers.Folders);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) => CategoryHelpers.IsFolder(path);
}
