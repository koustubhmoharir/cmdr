using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>
/// The session folders of Claude in the temporary folder: <c>claude-&lt;user&gt;/s/&lt;number&gt;</c>, and <c>claude-&lt;user&gt;/-&lt;project&gt;/&lt;session&gt;</c>. They
/// cannot be rebuilt.
/// </summary>
public sealed class ClaudeScratchCategory : CleanupCategory
{
    private static readonly Regex SessionsFolder = new(@"^claude-[0-9]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Number = new(@"^[0-9]+\z", RegexOptions.CultureInvariant);

    public override string Id => "claudeScratch";

    public override string Title => "Claude session scratch";

    public override string Why => "Session folders that have not been used for a week.";

    public override string Cost => "What they held is lost; it cannot be rebuilt.";

    public override bool Rebuildable => false;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(7);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) =>
        [
            Path.Join(environment.Platform.TempFolder, "claude-" + environment.Platform.UserToken, "s"),
            Path.Join(environment.Platform.TempFolder, "claude-" + environment.Platform.UserToken),
        ];

    internal override bool AcceptsFolder(string folder) => SessionsFolder.IsMatch(CategoryHelpers.NameOf(folder)) || (CategoryHelpers.NameOf(folder) == "s" && SessionsFolder.IsMatch(CategoryHelpers.ParentNameOf(folder)));

    internal override string ExpectedFolder => "a folder named claude-…, or s in one";

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => CategoryHelpers.NameOf(folder) == "s"
            ? CategoryHelpers.Folders(folder)
            : CategoryHelpers.Folders(folder).Where(project => CategoryHelpers.NameOf(project).StartsWith('-')).SelectMany(CategoryHelpers.Folders))
            .Where(IsSession);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        CategoryHelpers.IsFolder(path) && IsSession(path);

    // A numbered folder in s, or any folder in the folder of a project, whose name is its path with dashes.
    private static bool IsSession(string path)
    {
        string parent = Path.GetDirectoryName(path) ?? string.Empty;
        string name = CategoryHelpers.NameOf(parent);
        return SessionsFolder.IsMatch(CategoryHelpers.ParentNameOf(parent))
            && (name.StartsWith('-') || (name == "s" && Number.IsMatch(CategoryHelpers.NameOf(path))));
    }
}
