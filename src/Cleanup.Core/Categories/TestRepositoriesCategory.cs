using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>
/// The throwaway git repositories of test runs: a folder named <c>tmp</c> and eight characters, holding only a <c>.git</c> folder with no remote.
/// Only the times of files count, since git touches folders when it reads them.
/// </summary>
public sealed class TestRepositoriesCategory : CleanupCategory
{
    private static readonly Regex Name = new(@"^tmp[a-z0-9_]{8}\z", RegexOptions.CultureInvariant);

    public override string Id => "testRepositories";

    public override string Title => "Test git repositories";

    public override string Why => "Made by test runs, with no remote, and not changed for a week.";

    public override string Cost => "None.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromDays(7);

    public override ClockMeasure Clock => ClockMeasure.FileWrites;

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
        if (entries.Count != 1 || entries[0] != ".git")
        {
            return false;
        }

        // A remote in the configuration makes it someone's clone, not a throwaway repository. A configuration that cannot be read is not checked.
        string config = Path.Combine(path, ".git", "config");
        try
        {
            return File.Exists(config) && File.ReadLines(config).All(line => !line.TrimStart().StartsWith("[remote", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
