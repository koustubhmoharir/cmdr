using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The work folders of Go builds (<c>go-build&lt;digits&gt;</c>) in the temporary folder.</summary>
public sealed class GoBuildTempCategory : CleanupCategory
{
    private static readonly Regex Name = new(@"^go-build[0-9]+\z", RegexOptions.CultureInvariant);

    public override string Id => "goBuildTemp";

    public override string Title => "Go build work folders";

    public override string Why => "Go removes its work folder when a build ends, so one left behind belongs to a build that has ended.";

    public override string Cost => "None that matters.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromHours(3);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => CategoryHelpers.Named(folder, Name)).Where(CategoryHelpers.IsFolder);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        CategoryHelpers.IsFolder(path) && Name.IsMatch(CategoryHelpers.NameOf(path));
}
