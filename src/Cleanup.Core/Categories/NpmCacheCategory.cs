using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The npm download cache, <c>~/.npm/_cacache</c>.</summary>
public sealed class NpmCacheCategory : CleanupCategory
{
    private static readonly Regex Name = new(@"^_cacache\z", RegexOptions.CultureInvariant);

    public override string Id => "npmCache";

    public override string Title => "npm download cache";

    public override string Why => "npm fetches packages again when a project needs them.";

    public override string Cost => "Installs download their packages again.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override TimeSpan DefaultIdle => TimeSpan.FromHours(1);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [environment.Platform.Kind == PlatformKind.Windows ? Path.Join(environment.LocalAppData, "npm-cache") : Path.Join(environment.Platform.HomeFolder, ".npm")];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => CategoryHelpers.Named(folder, Name)).Where(CategoryHelpers.IsFolder);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        CategoryHelpers.IsFolder(path) && Name.IsMatch(CategoryHelpers.NameOf(path));
}
