using System.Text.RegularExpressions;
using Cleanup.Core.Config;

namespace Cleanup.Core.Categories;

/// <summary>Empty folders in the temporary folder whose name is six letters and digits, which programs leave behind.</summary>
public sealed class EmptyTempFoldersCategory : CleanupCategory
{
    private static readonly Regex Name = new(@"^[A-Za-z0-9]{6}\z", RegexOptions.CultureInvariant);

    public override string Id => "emptyTempFolders";

    public override string Title => "Empty temp folders";

    public override string Why => "Folders with nothing in them, left in the temporary folder by programs.";

    public override string Cost => "None.";

    public override bool Rebuildable => true;

    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Linux];

    public override bool DefaultSelected => true;

    public override TimeSpan DefaultIdle => TimeSpan.FromHours(6);

    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.SelectMany(folder => CategoryHelpers.Named(folder, Name)).Where(CategoryHelpers.IsFolder);

    internal override bool ConditionHolds(string path, CleanupEnvironment environment) =>
        CategoryHelpers.IsFolder(path)
        && Name.IsMatch(CategoryHelpers.NameOf(path))
        && !CategoryHelpers.Entries(path).Any();
}
