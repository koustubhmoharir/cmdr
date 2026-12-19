using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The temporary folders of MSBuild: <c>MSBuildTemp&lt;name&gt;</c>, and <c>MSBuild&lt;pid&gt;</c> when that process has ended.</summary>
public sealed class MSBuildTempCategory : CleanupCategory
{
    private static readonly Regex TempName = new(@"^MSBuildTemp[A-Za-z0-9]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex PidName = new(@"^MSBuild(?<pid>[0-9]+)\z", RegexOptions.CultureInvariant);
    private static readonly Regex AnyName = new(@"^MSBuild(Temp[A-Za-z0-9]+|[0-9]+)\z", RegexOptions.CultureInvariant);

    public override string Id => "msbuildTemp";

    public override string Title => "MSBuild temp folders";

    public override string Why => "MSBuild makes one for each build node, and a node's folder is only needed while the node runs.";

    public override string Cost => "None that matters.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux, PlatformKind.Windows];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromHours(6);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders
            .SelectMany(folder => CategoryHelpers.Named(folder, AnyName))
            .Where(path => CategoryHelpers.IsFolder(path) && ConditionHolds(path, environment));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        if (!CategoryHelpers.IsFolder(path))
        {
            return false;
        }

        string name = CategoryHelpers.NameOf(path);
        if (TempName.IsMatch(name))
        {
            return true;
        }

        int? pid = CategoryHelpers.ProcessIdOf(PidName, name);
        return environment.Platform.Kind == PlatformKind.Linux && pid is { } id && !environment.Platform.IsProcessRunning(id);
    }
}
