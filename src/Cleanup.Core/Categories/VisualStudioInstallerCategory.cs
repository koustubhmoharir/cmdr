using System.Text.RegularExpressions;
using Cleanup.Core.Config;
using static Cleanup.Core.Categories.CategoryHelpers;

namespace Cleanup.Core.Categories;

/// <summary>Extracted Visual Studio installer files left in the temporary folder.</summary>
public sealed class VisualStudioInstallerCategory : CleanupCategory
{
    private static readonly Regex Name = new(@"^[a-z0-9]{8}\.[a-z0-9]{3}\z", RegexOptions.CultureInvariant);
    private static readonly string[] Markers = ["setup.exe", "vs_installer.exe", "vs_installer.version.json", "VSInstallerElevationService.exe", "vswhere.exe"];

    public override string Id => "visualStudioInstaller";
    public override string Title => "Visual Studio installer temporary files";
    public override string Why => "These are extracted Visual Studio installer files in the temporary folder. Avoid cleaning them during Visual Studio installation or updates.";
    public override string Cost => "The installer may need to extract these files again when it runs.";
    public override bool Rebuildable => true;
    public override IReadOnlyList<PlatformKind> Platforms => [PlatformKind.Windows];
    public override TimeSpan DefaultIdle => TimeSpan.FromDays(3);
    public override IReadOnlyList<string> DefaultFolders(CleanupEnvironment environment) => [environment.Platform.TempFolder];

    internal override IEnumerable<string> Candidates(IReadOnlyList<string> folders, CleanupEnvironment environment) =>
        folders.Where(folder => CleanupPaths.Same(folder, environment.Platform.TempFolder) && PlainDirectory(folder))
            .SelectMany(folder => CategoryHelpers.Named(folder, Name))
            .Where(path => ConditionHolds(path, environment));

    internal override bool ConditionHolds(string path, CleanupEnvironment environment)
    {
        string? parent = Path.GetDirectoryName(path);
        return environment.Platform.Kind == PlatformKind.Windows && parent is not null &&
            CleanupPaths.Same(parent, environment.Platform.TempFolder) && PlainDirectory(parent) &&
            Name.IsMatch(Path.GetFileName(path)) && PlainDirectory(path) &&
            Markers.All(marker => PlainFile(Path.Join(path, marker))) && PlainDirectory(Path.Join(path, "resources"));
    }
}
