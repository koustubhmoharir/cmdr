using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The Vitest transform caches: a folder of 21 characters in the temporary folder whose only entry is <c>ssr</c>.</summary>
public sealed class VitestCachesCategory : CleanupCategory
{
    private static readonly Regex Name = new(@"^[A-Za-z0-9_-]{21}\z", RegexOptions.CultureInvariant);

    public override string Id => "vitestCaches";

    public override string Title => "Vitest transform caches";

    public override string Why => "Vitest builds the cache again when a test runs.";

    public override string Cost => "The first test run after this is slower.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(1);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => CategoryHelpers.Named(folder, Name)).Where(CategoryHelpers.IsFolder);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        if (!CategoryHelpers.IsFolder(path) || !Name.IsMatch(CategoryHelpers.NameOf(path)))
        {
            return false;
        }

        List<string> entries = CategoryHelpers.Entries(path).Select(CategoryHelpers.NameOf).ToList();
        return entries.Count == 1 && entries[0] == "ssr";
    }
}
