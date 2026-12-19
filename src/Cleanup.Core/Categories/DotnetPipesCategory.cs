using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>The debugger and diagnostic pipes of .NET processes in the temporary folder, of processes that have ended.</summary>
public sealed class DotnetPipesCategory : CleanupCategory
{
    private static readonly Regex Name = new("^(?:clr-debug-pipe|dotnet-diagnostic)-(?<pid>[0-9]+)-", RegexOptions.CultureInvariant);
    private static readonly Regex AnyName = new("^(?:clr-debug-pipe|dotnet-diagnostic)-[0-9]+-", RegexOptions.CultureInvariant);

    public override string Id => "dotnetPipes";

    public override string Title => ".NET debugger and diagnostic pipes";

    public override string Why => "Each belongs to a .NET process, and a process that has ended has no use for it.";

    public override string Cost => "None.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override bool DefaultSelected => true;

    // No idle time: the process is already gone, so only the time in the future is checked.
    public override bool TakesIdle => false;

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => CategoryHelpers.Named(folder, AnyName));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        int? pid = CategoryHelpers.ProcessIdOf(Name, CategoryHelpers.NameOf(path));
        return pid is { } id && Path.Exists(path) && !environment.Platform.IsProcessRunning(id);
    }
}
