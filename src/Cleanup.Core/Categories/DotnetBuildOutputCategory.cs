using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>
/// The build output of projects: <c>&lt;folder&gt;/&lt;project&gt;/debug*</c> and <c>release*</c>. Not ticked, since a project builds again on demand but
/// the output may be wanted. A copied file keeps its modification time, so the change time decides whether the output is in use.
/// </summary>
public sealed class DotnetBuildOutputCategory : CleanupCategory
{
    private static readonly Regex OutputName = new("^(debug|release)", RegexOptions.CultureInvariant);

    public override string Id => "dotnetBuildOutput";

    public override string Title => ".NET build output";

    public override string Why => "Build output that has not been built again for two weeks, and holds no App_Data file.";

    public override string Cost => "The project builds again before it can run.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(14);

    public override ClockMeasure Clock => ClockMeasure.ChangeTimes;

    // The projects and their build folders are the user's, so the configuration names them.
    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [];

    internal override bool AcceptsFolder(string folder) => CategoryHelpers.NameOf(folder) == "bin";

    internal override string ExpectedFolder => "a folder named bin";

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders
            .SelectMany(CategoryHelpers.Folders)
            .SelectMany(CategoryHelpers.Folders)
            .Where(output => OutputName.IsMatch(CategoryHelpers.NameOf(output)));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        CategoryHelpers.IsFolder(path)
        && OutputName.IsMatch(CategoryHelpers.NameOf(path))
        && !HasAppDataFile(path);

    /// <summary>Whether a folder named App_Data below the output holds a file. An unreadable one counts as holding one.</summary>
    private static bool HasAppDataFile(string output)
    {
        try
        {
            return Directory.EnumerateDirectories(output, "App_Data", SearchOption.AllDirectories)
                .Any(appData => Directory.EnumerateFiles(appData, "*", SearchOption.AllDirectories).Any());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
